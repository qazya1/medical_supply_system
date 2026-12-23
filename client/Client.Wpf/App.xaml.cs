using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using Client.Core;
using Client.Infrastructure;

namespace Client.Wpf;

public partial class App : Application
{
    private readonly CancellationTokenSource _shutdown = new();
    private HttpApiDeviceClient? _api;
    private readonly SemaphoreSlim _pollingChanges = new(1, 1);
    private EventsReceiver? _eventsReceiver;
    private SessionContext? _session;
    private MainViewModel? _viewModel;
    private Session? _polledSession;
    private CancellationTokenSource? _pollingCancellation;
    private Task? _pollingTask;
    private bool _closing;
    private bool _canClose;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var cancellationToken = _shutdown.Token;

        try
        {
            var databasePath = Environment.GetEnvironmentVariable("CLIENT_DATABASE")
                ?? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "MedicationSystem", "client.db");
            var database = new LocalDatabase(databasePath);
            await database.InitializeAsync();
            cancellationToken.ThrowIfCancellationRequested();

            var deviceStorage = new DeviceStorage(database);
            var scheduleStorage = new ScheduleStorage(database);
            var templateStorage = new TemplateStorage(database);
            var eventStorage = new EventStorage(database);
            var session = new SessionContext();

            var deviceAddress = Environment.GetEnvironmentVariable("CLIENT_DEVICE_URL")
                ?? "http://127.0.0.1:5000/";
            var address = new Uri(deviceAddress);
            var httpClient = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            {
                BaseAddress = address
            };
            var api = new HttpApiDeviceClient(httpClient, session);
            _api = api;
            var auth = new AuthenticationManager(api, deviceStorage, session);
            var schedule = new ScheduleManager(scheduleStorage, templateStorage, deviceStorage);
            var state = new DeviceStateManager(api);
            var loading = new LoadingManager(api, scheduleStorage, state, auth, session);
            var statistics = new StatisticsManager(scheduleStorage, eventStorage);
            _eventsReceiver = new EventsReceiver(api, eventStorage, auth, state, session, TimeSpan.FromSeconds(2));
            _session = session;

            var viewModel = new MainViewModel(auth, schedule, loading, statistics, eventStorage, cancellationToken);
            _viewModel = viewModel;
            await auth.RestoreSessionAsync();
            cancellationToken.ThrowIfCancellationRequested();

            if (session.Current is null)
            {
                viewModel.ShowLogin();
            }
            else
            {
                viewModel.ShowSchedule();
            }

            MainWindow = new MainWindow { DataContext = viewModel };
            MainWindow.Closing += OnMainWindowClosing;
            session.SessionChanged += OnSessionChanged;
            _eventsReceiver.EventsReceived += OnEventsReceived;
            _eventsReceiver.SynchronizationStatusChanged += OnSynchronizationStatusChanged;
            MainWindow.Show();
            await ReconcilePollingAsync();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            // Report the kind of failure without including connection or session data.
            MessageBox.Show($"Не удалось запустить приложение ({exception.GetType().Name}).",
                "MedicationSystem", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        // Queue the change so invalidation inside the receiver never awaits itself.
        _ = Dispatcher.InvokeAsync(ReconcilePollingAsync);
    }

    private async Task ReconcilePollingAsync()
    {
        await _pollingChanges.WaitAsync();
        try
        {
            var desired = _closing ? null : _session?.Current;
            if (ReferenceEquals(desired, _polledSession))
            {
                return;
            }

            await StopPollingAsync();
            if (_closing || _shutdown.IsCancellationRequested)
            {
                return;
            }

            desired = _session?.Current;
            if (desired is null)
            {
                _viewModel?.SetEventConnection(null);
                if (_viewModel?.CurrentViewModel is not LoginViewModel)
                {
                    _viewModel?.ShowLogin();
                }

                return;
            }

            _polledSession = desired;
            _viewModel?.SetEventConnection(null, connecting: true);
            _pollingCancellation = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
            _pollingTask = _eventsReceiver!.RunAsync(_pollingCancellation.Token);
        }
        finally
        {
            _pollingChanges.Release();
        }
    }

    private async Task StopPollingAsync()
    {
        _pollingCancellation?.Cancel();
        try
        {
            if (_pollingTask is { } task)
            {
                await task;
            }
        }
        catch (Exception failure)
        {
            Trace.TraceError("Event polling stopped with an error ({0}).", failure.GetType().Name);
        }
        finally
        {
            _pollingCancellation?.Dispose();
            _pollingCancellation = null;
            _pollingTask = null;
            _polledSession = null;
        }
    }

    private void OnEventsReceived(object? sender, IReadOnlyList<DeviceEvent> events) =>
        PostForCurrentSession(viewModel => viewModel.ReceiveEvents(events));

    private void OnSynchronizationStatusChanged(object? sender, bool succeeded) =>
        PostForCurrentSession(viewModel => viewModel.SetEventConnection(succeeded));

    private void PostForCurrentSession(Action<MainViewModel> update)
    {
        var receivedFor = Volatile.Read(ref _polledSession);
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (!_closing && receivedFor is not null
                && ReferenceEquals(receivedFor, _session?.Current) && _viewModel is { } viewModel)
            {
                update(viewModel);
            }
        });
    }

    private async void OnMainWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_canClose)
        {
            return;
        }

        e.Cancel = true;
        if (_closing)
        {
            return;
        }

        _closing = true;
        _shutdown.Cancel();
        await ReconcilePollingAsync();
        // Leave the original Closing event before requesting close again.
        await System.Windows.Threading.Dispatcher.Yield();
        _canClose = true;
        MainWindow.Close();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _closing = true;
        if (_session is not null)
        {
            _session.SessionChanged -= OnSessionChanged;
        }

        _shutdown.Cancel();
        if (_pollingTask is { IsCompleted: false } task)
        {
            // Application.Shutdown can bypass the cancellable Closing event.
            // Keep the HTTP client alive until the cancelled request unwinds.
            _ = DisposeAfterPollingAsync(task, _api, _pollingCancellation, _shutdown);
        }
        else
        {
            _pollingCancellation?.Dispose();
            _api?.Dispose();
            _shutdown.Dispose();
        }

        base.OnExit(e);
    }

    private static async Task DisposeAfterPollingAsync(
        Task task, HttpApiDeviceClient? api, CancellationTokenSource? polling, CancellationTokenSource shutdown)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            Trace.TraceError("Event polling stopped with an error ({0}).", failure.GetType().Name);
        }
        finally
        {
            polling?.Dispose();
            api?.Dispose();
            shutdown.Dispose();
        }
    }
}
