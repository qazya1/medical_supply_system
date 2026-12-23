using Client.Core;

namespace Client.Wpf;

public sealed class MainViewModel : ViewModelBase
{
    private readonly AuthenticationManager _auth;
    private readonly CancellationToken _cancellationToken;

    private readonly ScheduleManager _schedule;
    private readonly LoadingManager _loading;
    private readonly StatisticsManager _statistics;
    private readonly IEventStorage _eventStorage;

    public MainViewModel(
        AuthenticationManager auth,
        ScheduleManager schedule,
        LoadingManager loading,
        StatisticsManager statistics,
        IEventStorage eventStorage,
        CancellationToken cancellationToken)
    {
        _auth = auth;
        _schedule = schedule;
        _loading = loading;
        _statistics = statistics;
        _eventStorage = eventStorage;
        _cancellationToken = cancellationToken;
    }

    public ViewModelBase? CurrentViewModel { get; private set; }

    public void ShowLogin() => NavigateTo(new LoginViewModel(_auth, this, _cancellationToken));

    public void ShowChangePassword() =>
        NavigateTo(new ChangePasswordViewModel(_auth, this, _cancellationToken));

    public void ShowSchedule() => NavigateTo(new ScheduleViewModel(_schedule, _loading, _eventStorage, this, _cancellationToken));

    public void ShowScheduleEditor(Schedule draft, bool hasSavedDraft) =>
        NavigateTo(new ScheduleEditorViewModel(_schedule, this, draft, hasSavedDraft));

    public string? EventConnection { get; private set; }

    public string? EventSummary { get; private set; }

    public void SetEventConnection(bool? succeeded, bool connecting = false)
    {
        EventConnection = succeeded switch
        {
            true => "Опрос журнала работает",
            false => "Не удалось синхронизировать журнал. Опрос продолжится.",
            null when connecting => "Подключение к журналу событий…",
            _ => null
        };
        if (succeeded is null)
        {
            EventSummary = null;
            OnPropertyChanged(nameof(EventSummary));
        }

        OnPropertyChanged(nameof(EventConnection));
    }

    public void ReceiveEvents(IReadOnlyList<DeviceEvent> events)
    {
        var latest = events[^1];
        var description = latest.EventType switch
        {
            DeviceEventType.CellUnlocked => "ячейка разблокирована",
            DeviceEventType.CellOpened => "ячейка открыта",
            DeviceEventType.CellClosed => "ячейка закрыта",
            DeviceEventType.CellLocked => "ячейка заблокирована",
            DeviceEventType.IntakeDue => "наступило время приёма",
            DeviceEventType.LoadingRequired => "требуется загрузка",
            _ => "ошибка устройства"
        };
        EventSummary = $"Новых событий: {events.Count}. Последнее в {latest.OccurredAt:HH:mm:ss} — {description}.";
        OnPropertyChanged(nameof(EventSummary));
        if (CurrentViewModel is ScheduleViewModel schedule)
        {
            schedule.ApplyEvents(events);
            schedule.UpdateDeviceLabel();
        }
        else if (CurrentViewModel is LoadingViewModel loading)
        {
            loading.RequestRefresh();
        }
    }

    public async Task LogoutAsync()
    {
        await _auth.LogoutAsync();
        if (!_cancellationToken.IsCancellationRequested)
        {
            ShowLogin();
        }
    }

    public void ShowLoading(Schedule schedule, string? message = null) =>
        NavigateTo(new LoadingViewModel(_loading, this, schedule, _cancellationToken, message));

    public void ShowStatistics() =>
        NavigateTo(new StatisticsViewModel(_statistics, _schedule, this));

    public void NavigateTo(ViewModelBase viewModel)
    {
        CurrentViewModel = viewModel;
        OnPropertyChanged(nameof(CurrentViewModel));
    }
}
