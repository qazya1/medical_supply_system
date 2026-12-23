using System.Windows;
using System.Windows.Input;
using Client.Core;

namespace Client.Wpf;

public sealed class ScheduleViewModel : ViewModelBase
{
    private readonly ScheduleManager _manager;
    private readonly LoadingManager _loadingManager;
    private readonly MainViewModel _navigation;
    private readonly IEventStorage _eventStorage;
    private readonly CancellationToken _cancellationToken;
    private ScheduleRow? _selectedEntry;
    private bool _isIdle = true;
    private string? _message;

    public ScheduleViewModel(
        ScheduleManager manager, LoadingManager loadingManager, IEventStorage eventStorage,
        MainViewModel navigation, CancellationToken cancellationToken)
    {
        _manager = manager;
        _loadingManager = loadingManager;
        _navigation = navigation;
        _eventStorage = eventStorage;
        _cancellationToken = cancellationToken;
        OpenEditorCommand = new AsyncCommand(_ => OpenEditorAsync(continueDraft: true));
        NewDraftCommand = new AsyncCommand(_ => OpenEditorAsync(continueDraft: false));
        CopyScheduleCommand = new AsyncCommand(CopyScheduleAsync);
        UpdateResultCommand = new AsyncCommand(_ => UpdateSelectedAsync());
        SaveTemplateCommand = new AsyncCommand(SaveTemplateAsync);
        LogoutCommand = new AsyncCommand(_ => LogoutAsync());
        InstallCommand = new AsyncCommand(_ => InstallAsync());
        StartLoadingCommand = new AsyncCommand(_ => OpenLoadingAsync());
        FinishScheduleCommand = new AsyncCommand(_ => FinishScheduleAsync());
        ShowStatisticsCommand = new AsyncCommand(_ =>
        {
            _navigation.ShowStatistics();
            return Task.CompletedTask;
        });
        RefreshDeviceCommand = new AsyncCommand(_ => RefreshAsync());
    }

    public Schedule? Schedule { get; private set; }

    public Schedule? Draft { get; private set; }

    public IReadOnlyList<ScheduleRow> ActiveRows { get; private set; } = [];

    public IReadOnlyList<ScheduleRow> DraftRows { get; private set; } = [];

    public string ActiveLabel => Schedule is null ? "Активного расписания нет" : "Активное расписание";

    public string DraftLabel => Draft switch
    {
        null => "Сохранённого черновика нет",
        { InstallationPending: true } => "Отправленный черновик · требуется сверка",
        _ => "Сохранённый черновик"
    };

    public string DeviceLabel
    {
        get
        {
            var state = _loadingManager.Snapshot;
            if (state is null)
            {
                return "Состояние устройства неизвестно";
            }

            var mode = state.Mode switch
            {
                DeviceState.Idle => "Ожидание расписания",
                DeviceState.AwaitingLoading => "Ожидание загрузки",
                DeviceState.Loading => "Загрузка",
                _ => "Исполнение"
            };
            var age = _loadingManager.IsStale ? " · снимок устарел" : "";
            return state.ScheduleId is { } id ? $"{mode} · расписание №{id}{age}" : $"{mode}{age}";
        }
    }

    public void UpdateDeviceLabel() => OnPropertyChanged(nameof(DeviceLabel));

    public ScheduleRow? SelectedEntry
    {
        get => _selectedEntry;
        set
        {
            _selectedEntry = value;
            SelectedStatus = value?.Status ?? ActualIntakeStatus.Unknown;
            OnPropertyChanged(nameof(SelectedStatus));
        }
    }

    public string TemplateName { get; set; } = "";

    public IReadOnlyList<StatusOption> StatusOptions { get; } =
    [
        new(ActualIntakeStatus.Unknown, "Неизвестно"),
        new(ActualIntakeStatus.Taken, "Принято"),
        new(ActualIntakeStatus.NotTaken, "Не принято")
    ];

    public ActualIntakeStatus SelectedStatus { get; set; }

    public bool IsIdle
    {
        get => _isIdle;
        private set
        {
            _isIdle = value;
            OnPropertyChanged();
        }
    }

    public string? Message
    {
        get => _message;
        private set
        {
            _message = value;
            OnPropertyChanged();
        }
    }

    public ICommand OpenEditorCommand { get; }
    public ICommand NewDraftCommand { get; }
    public ICommand CopyScheduleCommand { get; }
    public ICommand UpdateResultCommand { get; }
    public ICommand SaveTemplateCommand { get; }
    public ICommand LogoutCommand { get; }

    public ICommand InstallCommand { get; }
    public ICommand StartLoadingCommand { get; }
    public ICommand FinishScheduleCommand { get; }
    public ICommand RefreshDeviceCommand { get; }
    public ICommand ShowStatisticsCommand { get; }

    public async Task RefreshAsync()
    {
        await RunAsync(LoadAsync, "Не удалось прочитать расписания.");
        try
        {
            await _loadingManager.RefreshDeviceAsync(_cancellationToken);
            UpdateDeviceLabel();
        }
        catch (OperationCanceledException) when (_cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            Message = "Не удалось обновить состояние устройства.";
            UpdateDeviceLabel();
        }
    }

    public Task LogoutAsync() => RunAsync(
        _navigation.LogoutAsync, "Не удалось удалить сохранённую сессию. Повторите выход.");

    private async Task LoadAsync()
    {
        var schedule = await _manager.GetCurrentScheduleAsync();
        var draft = await _manager.GetDraftAsync();
        Schedule = schedule;
        Draft = draft;
        ActiveRows = Rows(Schedule);
        DraftRows = Rows(Draft);
        OnPropertyChanged(nameof(Schedule));
        OnPropertyChanged(nameof(Draft));
        OnPropertyChanged(nameof(ActiveLabel));
        OnPropertyChanged(nameof(DraftLabel));
        OnPropertyChanged(nameof(ActiveRows));
        OnPropertyChanged(nameof(DraftRows));

        if (Schedule is { } active)
        {
            ApplyEvents(await _eventStorage.ReadEventsAsync(active.Id, cellId: null));
        }
    }

    public void ApplyEvents(IReadOnlyList<DeviceEvent> events)
    {
        if (Schedule is not { } active)
        {
            return;
        }

        var opened = events
            .Where(item => item.ScheduleId == active.Id && item.CellId is not null
                && item.EventType == DeviceEventType.CellOpened && item.DeviceMode == DeviceState.Execution)
            .Select(item => item.CellId)
            .ToHashSet();
        foreach (var row in ActiveRows)
        {
            if (opened.Contains(row.CellId))
            {
                row.MarkOpeningRegistered();
            }
        }
    }

    private Task CopyScheduleAsync(object? item)
    {
        if (item is Schedule source)
        {
            return OpenEditorAsync(continueDraft: false, source.Id);
        }

        Message = "Активного расписания для копирования нет.";
        return Task.CompletedTask;
    }

    private Task OpenEditorAsync(bool continueDraft, long? source = null) => RunAsync(async () =>
    {
        var saved = await _manager.GetDraftAsync();
        if (saved?.InstallationPending == true)
        {
            Message = "Сначала сверьте установку отправленного черновика.";
            return;
        }

        if (!continueDraft && saved is not null &&
            MessageBox.Show("При сохранении новой версии прежний черновик будет заменён. Продолжить?",
                "Новая версия расписания", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        var draft = continueDraft && saved is not null ? saved : await _manager.CreateDraft(source);
        _navigation.ShowScheduleEditor(draft, saved is not null);
    }, "Не удалось открыть редактор.");

    private Task InstallAsync() => RunAsync(async () =>
    {
        if (Draft is not { } draft)
        {
            Message = "Сначала сохраните черновик.";
            return;
        }

        var result = await _loadingManager.PrepareLoadingAsync(draft.Id, _cancellationToken);
        if (draft.InstallationPending && result.IsStateUncertain
            && !_loadingManager.IsStale && _loadingManager.Snapshot is { } observed
            && observed.ScheduleId != draft.Id && observed.Mode != DeviceState.Loading)
        {
            var confirmation = MessageBox.Show(
                DeviceLabel + "\n\nПредыдущий запрос ещё может быть выполнен. Повторно отправить ту же защищённую версию? Она может заменить текущее расписание устройства.",
                "Сверка отправленного черновика", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (confirmation == MessageBoxResult.Yes)
            {
                result = await _loadingManager.RetryInstallationAsync(draft.Id, observed, _cancellationToken);
            }
        }

        await LoadAsync();
        UpdateDeviceLabel();
        if (!result.IsSuccess)
        {
            Message = result.Error;
            return;
        }

        Message = "Расписание установлено. Загрузку можно начать сейчас или позже.";
        if (MessageBox.Show("Открыть загрузку сейчас?", "Расписание установлено",
            MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            await OpenLoadingCoreAsync();
        }
    }, "Не удалось согласовать установку расписания.");

    private Task OpenLoadingAsync() => RunAsync(OpenLoadingCoreAsync, "Не удалось открыть загрузку.");

    private async Task OpenLoadingCoreAsync()
    {
        if (Schedule is not { } active)
        {
            Message = "Сначала установите расписание.";
            return;
        }

        var fresh = await _loadingManager.RefreshDeviceAsync(_cancellationToken);
        UpdateDeviceLabel();
        if (!fresh.IsSuccess || _loadingManager.Snapshot?.ScheduleId != active.Id)
        {
            Message = fresh.Error ?? "Устройство использует другое расписание.";
            return;
        }

        string? warning = null;
        if (_loadingManager.Snapshot?.Mode == DeviceState.AwaitingLoading)
        {
            var result = await _loadingManager.BeginLoadingAsync(active.Id, _cancellationToken);
            warning = result.Error;
            await _loadingManager.RefreshDeviceAsync(_cancellationToken);
            UpdateDeviceLabel();
        }

        if (_cancellationToken.IsCancellationRequested
            || _loadingManager.Snapshot is not { Mode: DeviceState.Loading } snapshot
            || snapshot.ScheduleId != active.Id || _loadingManager.IsStale)
        {
            Message = warning ?? "Устройство не в режиме загрузки.";
            return;
        }

        _navigation.ShowLoading(active, warning);
    }

    private Task FinishScheduleAsync() => RunAsync(async () =>
    {
        if (Schedule is not { } active)
        {
            Message = "Активного расписания нет.";
            return;
        }

        if (MessageBox.Show("Завершить расписание? История останется в приложении.",
            "Завершить расписание", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        var result = await _loadingManager.FinishScheduleAsync(active.Id, _cancellationToken);
        await LoadAsync();
        await _loadingManager.RefreshDeviceAsync(_cancellationToken);
        UpdateDeviceLabel();
        Message = result.IsSuccess ? "Расписание завершено." : result.Error;
    }, "Не удалось согласовать завершение расписания.");

    private Task UpdateSelectedAsync() => RunAsync(async () =>
    {
        if (SelectedEntry is not { } entry)
        {
            Message = "Выберите порцию активного расписания.";
            return;
        }
    
        await _manager.UpdateActualStatusAsync(entry.Id, SelectedStatus, Schedule.Id);
        await LoadAsync();
        Message = "Фактический результат сохранён.";
    }, "Не удалось сохранить фактический результат.");

    private Task SaveTemplateAsync(object? item) => RunAsync(async () =>
    {
        if (item is not Schedule source)
        {
            Message = "Сначала сохраните расписание, которое хотите использовать как шаблон.";
            return;
        }

        await _manager.SaveTemplateAsync(TemplateName, source.Id);
        TemplateName = "";
        OnPropertyChanged(nameof(TemplateName));
        Message = "Шаблон сохранён.";
    }, "Не удалось сохранить шаблон.");

    private async Task RunAsync(Func<Task> action, string error)
    {
        if (!IsIdle)
        {
            return;
        }

        IsIdle = false;
        Message = null;
        try
        {
            await action();
        }
        catch (OperationCanceledException) when (_cancellationToken.IsCancellationRequested)
        {
        }
        catch (InvalidOperationException failure)
        {
            Message = failure.Message;
        }
        catch (Exception)
        {
            Message = error;
        }
        finally
        {
            IsIdle = true;
        }
    }

    private static IReadOnlyList<ScheduleRow> Rows(Schedule? schedule) =>
        schedule?.Entries.Select(entry => new ScheduleRow(
            entry.Id,
            entry.AppointmentTime,
            entry.CellId,
            string.Join(", ", entry.Doses.Select(dose => $"{dose.Name} × {dose.TabletCount}")),
            entry.ActualStatus,
            entry.ActualStatus switch
            {
                ActualIntakeStatus.Taken => "Принято",
                ActualIntakeStatus.NotTaken => "Не принято",
                ActualIntakeStatus.Cancelled => "Отменено",
                _ => "Неизвестно"
            })).ToArray() ?? [];

    public sealed class ScheduleRow : ViewModelBase
    {
        private AccessEvidence _access = AccessEvidence.Unknown;

        public ScheduleRow(
            long id, DateTime appointmentTime, int? cellId, string doses,
            ActualIntakeStatus status, string actualStatus)
        {
            Id = id;
            AppointmentTime = appointmentTime;
            CellId = cellId;
            Doses = doses;
            Status = status;
            ActualStatus = actualStatus;
        }

        public long Id { get; }
        public DateTime AppointmentTime { get; }
        public int? CellId { get; }
        public string Doses { get; }
        public ActualIntakeStatus Status { get; }
        public string ActualStatus { get; }
        public string Evidence => _access == AccessEvidence.AccessRegistered
            ? "Открытие зарегистрировано"
            : "Нет сведений";

        public void MarkOpeningRegistered()
        {
            if (_access == AccessEvidence.AccessRegistered)
            {
                return;
            }

            _access = AccessEvidence.AccessRegistered;
            OnPropertyChanged(nameof(Evidence));
        }
    }

    public sealed record StatusOption(ActualIntakeStatus Value, string Label);
}
