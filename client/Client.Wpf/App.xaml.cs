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
    private EventsReceiver? _eventsReceiver;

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
            var loading = new LoadingManager(api, scheduleStorage, state);
            var statistics = new StatisticsManager(scheduleStorage, eventStorage);
            _eventsReceiver = new EventsReceiver(api, eventStorage, auth, state, TimeSpan.FromSeconds(2));

            var viewModel = new MainViewModel(auth, schedule, loading, statistics, cancellationToken);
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
            MainWindow.Show();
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

    protected override void OnExit(ExitEventArgs e)
    {
        _shutdown.Cancel();
        _api?.Dispose();
        _shutdown.Dispose();
        base.OnExit(e);
    }
}
