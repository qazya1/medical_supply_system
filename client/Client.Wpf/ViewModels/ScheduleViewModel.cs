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
    private ScheduleRow? _selectedEntry;
    private bool _isIdle = true;
    private string? _message;

    public ScheduleViewModel(
        ScheduleManager manager, LoadingManager loadingManager, IEventStorage eventStorage, MainViewModel navigation)
    {
        _manager = manager;
        _loadingManager = loadingManager;
        _navigation = navigation;
        _eventStorage = eventStorage;
        OpenEditorCommand = new AsyncCommand(_ => OpenEditorAsync(continueDraft: true));
        NewDraftCommand = new AsyncCommand(_ => OpenEditorAsync(continueDraft: false));
        CopyScheduleCommand = new AsyncCommand(CopyScheduleAsync);
        UpdateResultCommand = new AsyncCommand(_ => UpdateSelectedAsync());
        SaveTemplateCommand = new AsyncCommand(SaveTemplateAsync);
        LogoutCommand = new AsyncCommand(_ => LogoutAsync());
    }

    public Schedule? Schedule { get; private set; }

    public Schedule? Draft { get; private set; }

    public IReadOnlyList<ScheduleRow> ActiveRows { get; private set; } = [];

    public IReadOnlyList<ScheduleRow> DraftRows { get; private set; } = [];

    public string ActiveLabel => Schedule is null ? "Активного расписания нет" : "Активное расписание";

    public string DraftLabel => Draft is null ? "Сохранённого черновика нет" : "Сохранённый черновик";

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

    public ICommand InstallCommand => throw new NotImplementedException();

    public Task RefreshAsync() => RunAsync(LoadAsync, "Не удалось прочитать расписания.");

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
        if (!continueDraft && saved is not null &&
            MessageBox.Show("При сохранении новой версии прежний черновик будет заменён. Продолжить?",
                "Новая версия расписания", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        var draft = continueDraft && saved is not null ? saved : await _manager.CreateDraft(source);
        _navigation.ShowScheduleEditor(draft, saved is not null);
    }, "Не удалось открыть редактор.");

    private Task UpdateSelectedAsync() => RunAsync(async () =>
    {
        if (SelectedEntry is not { } entry)
        {
            Message = "Выберите порцию активного расписания.";
            return;
        }

        await _manager.UpdateActualStatusAsync(entry.Id, SelectedStatus);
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
