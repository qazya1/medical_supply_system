using System.Windows;
using System.Windows.Input;
using Client.Core;

namespace Client.Wpf;

public sealed class LoadingViewModel : ViewModelBase
{
    private readonly LoadingManager _manager;
    private readonly MainViewModel _navigation;
    private readonly Schedule _schedule;
    private readonly CancellationToken _cancellationToken;
    private bool _refreshPending;
    private bool _isIdle = true;
    private long? _selectedEntryId;

    public LoadingViewModel(
        LoadingManager manager, MainViewModel navigation, Schedule schedule,
        CancellationToken cancellationToken, string? message)
    {
        _manager = manager;
        _navigation = navigation;
        _schedule = schedule;
        _cancellationToken = cancellationToken;
        Message = message;
        RefreshCommand = new AsyncCommand(_ => RefreshAsync());
        SelectCommand = new AsyncCommand(_ => RunAsync(SelectEntryAsync));
        PreviousCommand = new AsyncCommand(_ => RunAsync(() => MoveAsync(-1)));
        NextCommand = new AsyncCommand(_ => RunAsync(() => MoveAsync(1)));
        SkipCommand = NextCommand;
        ConfirmCommand = new AsyncCommand(_ => RunAsync(ConfirmLoadedAsync));
        SynchronizeCommand = new AsyncCommand(_ => RunAsync(SynchronizeAsync));
        CompleteCommand = new AsyncCommand(_ => RunAsync(CompleteAsync));
        CancelCommand = new AsyncCommand(_ => RunAsync(CancelAsync));
        BackCommand = new AsyncCommand(_ =>
        {
            if (IsIdle)
            {
                _navigation.ShowSchedule();
            }
            return Task.CompletedTask;
        });
        UpdateRows();
    }

    public LoadingProgress? Progress { get; private set; }

    public bool IsIdle
    {
        get => _isIdle;
        private set
        {
            _isIdle = value;
            OnPropertyChanged();
        }
    }

    public long? SelectedEntryId
    {
        get => _selectedEntryId;
        set
        {
            _selectedEntryId = value;
            OnPropertyChanged();
        }
    }

    public IReadOnlyList<LoadingRow> Rows { get; private set; } = [];

    public string? Message { get; private set; }

    public string DeviceStatus => _manager.IsStale
        ? "Снимок устройства устарел"
        : Progress?.TimeSynchronized == true ? "Время синхронизировано" : "Требуется синхронизация времени";

    public string DeviceSelection => Progress?.SelectedCellId is { } cell
        ? $"На устройстве выбрана ячейка {cell}."
        : "На устройстве ячейка не выбрана.";

    public ICommand RefreshCommand { get; }
    public ICommand SelectCommand { get; }
    public ICommand PreviousCommand { get; }
    public ICommand NextCommand { get; }
    public ICommand SkipCommand { get; }
    public ICommand ConfirmCommand { get; }
    public ICommand SynchronizeCommand { get; }
    public ICommand CompleteCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand BackCommand { get; }

    public async Task RefreshAsync()
    {
        if (!IsIdle)
        {
            _refreshPending = true;
            return;
        }

        await RunAsync(RefreshCoreAsync);
    }

    public void RequestRefresh() => _ = RefreshAsync();

    private async Task RefreshCoreAsync()
    {
        Progress = await _manager.GetLoadingProgressAsync(_schedule.Id, _cancellationToken);
        UpdateRows();
    }

    private async Task SelectEntryAsync()
    {
        if (SelectedEntryId is not { } entry)
        {
            SetMessage("Выберите порцию.");
            return;
        }

        await ShowResultAsync(await _manager.SelectEntryAsync(entry, _cancellationToken),
            "Нажмите физическую кнопку симулятора, затем откройте выбранную ячейку.");
    }

    private async Task MoveAsync(int direction)
    {
        var index = _schedule.Entries.FindIndex(item => item.Id == SelectedEntryId);
        var next = index + direction;
        if (next < 0 || next >= _schedule.Entries.Count)
        {
            SetMessage("В этом направлении больше нет порций.");
            return;
        }

        SelectedEntryId = _schedule.Entries[next].Id;
        await SelectEntryAsync();
    }

    private async Task ConfirmLoadedAsync()
    {
        if (SelectedEntryId is not { } entry)
        {
            SetMessage("Выберите порцию.");
            return;
        }

        await _manager.ConfirmLoadedAsync(entry, _cancellationToken);
        SetMessage("Заполнение отмечено.");
        await RefreshCoreAsync();
    }

    private async Task SynchronizeAsync()
    {
        var time = DateTime.SpecifyKind(DateTime.Now, DateTimeKind.Unspecified);
        await ShowResultAsync(await _manager.SynchronizeTimeAsync(time, _cancellationToken), "Время синхронизировано.");
    }

    private async Task CompleteAsync()
    {
        await RefreshCoreAsync();
        if (Progress?.TimeSynchronized != true)
        {
            SetMessage("Перед завершением синхронизируйте часы устройства.");
            return;
        }

        var incomplete = Rows.Any(row => !row.Opened || !row.Confirmed);
        if (incomplete && MessageBox.Show("Некоторые порции загружены не полностью. Всё равно завершить загрузку?",
            "Неполная загрузка", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        var result = await _manager.CompleteLoadingAsync(_schedule.Id, incomplete, _cancellationToken);
        if (result.IsSuccess && ReferenceEquals(_navigation.CurrentViewModel, this))
        {
            _navigation.ShowSchedule();
        }
        else
        {
            SetMessage(result.Error);
        }
    }

    private async Task CancelAsync()
    {
        var result = await _manager.CancelLoadingAsync(_schedule.Id, _cancellationToken);
        if (result.IsSuccess && ReferenceEquals(_navigation.CurrentViewModel, this))
        {
            _navigation.ShowSchedule();
        }
        else
        {
            SetMessage(result.Error);
        }
    }

    private async Task ShowResultAsync(OperationResult result, string success)
    {
        SetMessage(result.IsSuccess ? success : result.Error);
        if (result.IsSuccess)
        {
            await RefreshCoreAsync();
        }
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (!IsIdle)
        {
            return;
        }

        IsIdle = false;
        try
        {
            await action();
        }
        catch (OperationCanceledException) when (_cancellationToken.IsCancellationRequested)
        {
        }
        catch (InvalidOperationException error)
        {
            SetMessage(error.Message);
        }
        catch (Exception)
        {
            SetMessage("Операцию не удалось завершить. Сверьте состояние устройства.");
        }
        finally
        {
            OnPropertyChanged(nameof(DeviceStatus));
            IsIdle = true;
            if (_refreshPending && ReferenceEquals(_navigation.CurrentViewModel, this))
            {
                _refreshPending = false;
                RequestRefresh();
            }
        }
    }

    private void UpdateRows()
    {
        var selection = SelectedEntryId;
        var states = _manager.Snapshot?.CellsStates;
        Rows = _schedule.Entries.Select(item => new LoadingRow(
            item.Id, item.CellId, item.AppointmentTime,
            string.Join(", ", item.Doses.Select(dose => $"{dose.Name} × {dose.TabletCount}")),
            item.CellId is { } cell && states is not null && cell >= 1 && cell <= states.Count
                ? states[cell - 1] switch
                {
                    CellState.Locked => "Заблокирована",
                    CellState.Unlocked => "Разблокирована",
                    _ => "Открыта"
                }
                : "Нет сведений",
            item.CellId is { } opened && Progress?.OpenedCellIds.Contains(opened) == true,
            Progress?.ConfirmedEntryIds.Contains(item.Id) == true)).ToArray();
        OnPropertyChanged(nameof(Rows));
        SelectedEntryId = selection
            ?? Rows.FirstOrDefault(row => Progress?.SelectedCellId == row.CellId)?.Id
            ?? Rows.FirstOrDefault()?.Id;
        OnPropertyChanged(nameof(DeviceSelection));
    }

    private void SetMessage(string? text)
    {
        Message = text;
        OnPropertyChanged(nameof(Message));
    }

    public sealed record LoadingRow(
        long Id, int? CellId, DateTime AppointmentTime, string Doses, string PhysicalState, bool Opened, bool Confirmed);
}
