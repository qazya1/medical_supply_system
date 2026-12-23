using System.Windows.Input;
using Client.Core;

namespace Client.Wpf;

public sealed class StatisticsViewModel : ViewModelBase
{
    private readonly StatisticsManager _statisticsManager;
    private readonly ScheduleManager _scheduleManager;
    private StatisticsFilter _appliedFilter = new(null, null, null, null);
    private HistoryRow? _selectedRow;
    private HistoryRow? _details;
    private bool _isIdle = true;
    private static readonly ScheduleOption AllSchedules = new(null, "Все расписания");

    public StatisticsViewModel(
        StatisticsManager statisticsManager, ScheduleManager scheduleManager, MainViewModel navigation)
    {
        _statisticsManager = statisticsManager;
        _scheduleManager = scheduleManager;
        ApplyCommand = new AsyncCommand(_ => RefreshAsync());
        ResetCommand = new AsyncCommand(_ => ResetAsync());
        RefreshDetailsCommand = new AsyncCommand(_ => SelectedRow is { } row
            ? ShowDetailsAsync(row.Intake.Entry.Id)
            : Task.CompletedTask);
        UpdateStatusCommand = new AsyncCommand(_ => UpdateStatusAsync());
        BackCommand = new AsyncCommand(_ =>
        {
            navigation.ShowSchedule();
            return Task.CompletedTask;
        });
    }

    public DateTime? From { get; set; }
    public DateTime? Through { get; set; }
    public ScheduleOption? SelectedSchedule { get; set; } = AllSchedules;
    public string? MedicationName { get; set; }

    public StatisticsResult? Result { get; private set; }
    public IReadOnlyList<ScheduleOption> ScheduleOptions { get; private set; } = [AllSchedules];
    public IReadOnlyList<HistoryRow> History { get; private set; } = [];
    public IReadOnlyList<StatusOption> StatusOptions { get; } =
    [
        new(ActualIntakeStatus.Unknown, "Неизвестно"),
        new(ActualIntakeStatus.Taken, "Принято"),
        new(ActualIntakeStatus.NotTaken, "Не принято")
    ];

    public HistoryRow? SelectedRow
    {
        get => _selectedRow;
        set
        {
            if (_selectedRow == value)
            {
                return;
            }

            _selectedRow = value;
            OnPropertyChanged();
            SetDetails(value);
        }
    }

    public HistoryRow? Details => _details;
    public ActualIntakeStatus SelectedStatus { get; set; }
    public bool CanEditStatus => Details is { Intake.Entry.ActualStatus: not ActualIntakeStatus.Cancelled };

    public bool IsIdle => _isIdle;
    public string? Message { get; private set; }

    public ICommand ApplyCommand { get; }
    public ICommand ResetCommand { get; }
    public ICommand RefreshDetailsCommand { get; }
    public ICommand UpdateStatusCommand { get; }
    public ICommand BackCommand { get; }

    public Task RefreshAsync() => RunAsync(async () =>
    {
        var from = From?.Date;
        var through = Through?.Date;
        if (from > through)
        {
            throw new InvalidOperationException("Дата начала должна быть не позже даты окончания.");
        }

        // The date picker selects whole days; storage uses inclusive timestamps.
        var to = through is { } lastDay ? lastDay.AddTicks(TimeSpan.TicksPerDay - 1) : (DateTime?)null;
        await LoadAsync(new StatisticsFilter(from, to, SelectedSchedule?.Id, MedicationName));
    }, "Не удалось прочитать историю.");

    public Task ShowDetailsAsync(long entryId) => RunAsync(async () =>
    {
        SetDetails(new HistoryRow(await _statisticsManager.GetIntakeDetailsAsync(entryId)));
    }, "Не удалось обновить подробности порции.");

    private async Task LoadAsync(StatisticsFilter filter)
    {
        var result = await _statisticsManager.GetStatisticsAsync(filter);
        var selectedId = SelectedRow?.Intake.Entry.Id;
        _appliedFilter = filter;
        Result = result;
        if (filter.From is null && filter.To is null && filter.ScheduleId is null
            && string.IsNullOrWhiteSpace(filter.MedicationName))
        {
            ScheduleOptions = [
                AllSchedules,
                .. result.History.GroupBy(row => row.ScheduleId).OrderByDescending(group => group.Key)
                    .Select(group => new ScheduleOption(group.Key,
                        $"№{group.Key} · {group.First().Entry.AppointmentTime:dd.MM.yyyy}"))
            ];
            OnPropertyChanged(nameof(ScheduleOptions));
            SelectedSchedule = AllSchedules;
            OnPropertyChanged(nameof(SelectedSchedule));
        }

        History = result.History.Select(intake => new HistoryRow(intake)).ToArray();
        OnPropertyChanged(nameof(Result));
        OnPropertyChanged(nameof(History));
        SelectedRow = History.FirstOrDefault(row => row.Intake.Entry.Id == selectedId);
        if (History.Count == 0)
        {
            Message = "За выбранный период порций нет.";
        }
    }

    private Task ResetAsync() => RunAsync(async () =>
    {
        From = null;
        Through = null;
        SelectedSchedule = AllSchedules;
        MedicationName = null;
        OnPropertyChanged(nameof(From));
        OnPropertyChanged(nameof(Through));
        OnPropertyChanged(nameof(SelectedSchedule));
        OnPropertyChanged(nameof(MedicationName));
        await LoadAsync(new StatisticsFilter(null, null, null, null));
    }, "Не удалось прочитать историю.");

    private Task UpdateStatusAsync() => RunAsync(async () =>
    {
        if (!CanEditStatus || Details is not { } row)
        {
            return;
        }

        await _scheduleManager.UpdateActualStatusAsync(row.Intake.Entry.Id, SelectedStatus);
        await LoadAsync(_appliedFilter);
    }, "Не удалось уточнить фактический результат.");

    private async Task RunAsync(Func<Task> action, string error)
    {
        if (!_isIdle)
        {
            return;
        }

        _isIdle = false;
        Message = null;
        OnPropertyChanged(nameof(IsIdle));
        OnPropertyChanged(nameof(Message));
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
            _isIdle = true;
            OnPropertyChanged(nameof(IsIdle));
            OnPropertyChanged(nameof(Message));
        }
    }

    private void SetDetails(HistoryRow? details)
    {
        _details = details;
        SelectedStatus = details?.Intake.Entry.ActualStatus ?? ActualIntakeStatus.Unknown;
        OnPropertyChanged(nameof(Details));
        OnPropertyChanged(nameof(SelectedStatus));
        OnPropertyChanged(nameof(CanEditStatus));
    }

    public sealed record ScheduleOption(long? Id, string Label);
    public sealed record StatusOption(ActualIntakeStatus Value, string Label);

    public sealed class HistoryRow
    {
        public HistoryRow(IntakeDetails intake)
        {
            Intake = intake;
            Events = intake.Events.Select(item => new EventRow(item)).ToArray();
        }

        public IntakeDetails Intake { get; }
        public string Composition => string.Join(", ", Intake.Entry.Doses.Select(dose => $"{dose.Name} × {dose.TabletCount}"));
        public string PlannedTime => Intake.IsUpcoming ? "Предстоит" : "Наступило";
        public string ActualStatus => Intake.Entry.ActualStatus switch
        {
            ActualIntakeStatus.Taken => "Принято",
            ActualIntakeStatus.NotTaken => "Не принято",
            ActualIntakeStatus.Cancelled => "Отменено",
            _ => "Неизвестно"
        };
        public string Evidence => Intake.AccessEvidence switch
        {
            AccessEvidence.AccessRegistered => "Открытие зарегистрировано",
            AccessEvidence.NoOpeningRegistered => "Открытие не зарегистрировано",
            _ => "Нет сведений о ячейке"
        };
        public IReadOnlyList<EventRow> Events { get; }
    }

    public sealed record EventRow(DeviceEvent Event)
    {
        public string Mode => Event.DeviceMode switch
        {
            DeviceState.Loading => "Загрузка",
            DeviceState.Execution => "Исполнение",
            DeviceState.AwaitingLoading => "Ожидание загрузки",
            _ => "Ожидание расписания"
        };

        public string Label => Event.EventType switch
        {
            DeviceEventType.CellUnlocked => "Ячейка разблокирована",
            DeviceEventType.CellOpened => "Крышка открыта",
            DeviceEventType.CellClosed => "Крышка закрыта",
            DeviceEventType.CellLocked => "Ячейка заблокирована",
            DeviceEventType.IntakeDue => "Наступило время порции",
            DeviceEventType.LoadingRequired => "Требуется загрузка",
            _ => "Ошибка устройства"
        };
    }
}
