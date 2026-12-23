namespace Client.Core;

public sealed class LoadingManager
{
    private readonly IApiDeviceClient _api;
    private readonly IScheduleStorage _scheduleStorage;
    private readonly DeviceStateManager _deviceState;
    private readonly AuthenticationManager _auth;
    private readonly SessionContext _session;

    public LoadingManager(
        IApiDeviceClient api, IScheduleStorage scheduleStorage, DeviceStateManager deviceState,
        AuthenticationManager auth, SessionContext session)
    {
        _api = api;
        _scheduleStorage = scheduleStorage;
        _deviceState = deviceState;
        _auth = auth;
        _session = session;
    }

    public DeviceStateInfo? Snapshot => _deviceState.Snapshot;

    public bool IsStale => _deviceState.IsStale;

    public async Task<OperationResult> RefreshDeviceAsync(CancellationToken ct = default)
    {
        var (_, error) = await ReadFreshAsync(_session.Current, ct);
        return error ?? Success();
    }

    public Task<OperationResult> PrepareLoadingAsync(long scheduleId, CancellationToken ct = default) =>
        InstallAsync(scheduleId, observed: null, ct);

    public Task<OperationResult> RetryInstallationAsync(
        long scheduleId, DeviceStateInfo observed, CancellationToken ct = default) =>
        InstallAsync(scheduleId, observed, ct);

    private async Task<OperationResult> InstallAsync(long scheduleId, DeviceStateInfo? observed, CancellationToken ct)
    {
        var draft = await _scheduleStorage.GetScheduleAsync(scheduleId);
        if (draft is not { Status: ScheduleLifecycle.Draft })
        {
            return Failure(CommandAnswerCode.InvalidData, "Сохранённый черновик не найден.");
        }

        var session = _session.Current;
        var (snapshot, error) = await ReadFreshAsync(session, ct);
        if (snapshot is null)
        {
            return draft.InstallationPending
                ? Uncertain("Установка ещё не согласована. Восстановите связь и повторите сверку.")
                : error!;
        }

        var pending = draft.InstallationPending;
        if (pending)
        {
            if (IsInstalled(snapshot, scheduleId))
            {
                return await ActivateAsync(scheduleId);
            }

            // A fresh GET can overtake an earlier SET. Absence in the snapshot
            // cannot authorize editing or replacing the frozen version.
            if (observed is null || observed.ScheduleId != snapshot.ScheduleId || observed.Mode != snapshot.Mode)
            {
                return Uncertain("Устройство пока не подтвердило установку. Можно осознанно повторить отправку той же версии после сверки.");
            }
        }
        else if (observed is not null)
        {
            return Failure(CommandAnswerCode.InvalidData, "Состояние отправки черновика изменилось. Обновите экран.");
        }

        if (snapshot.ScheduleId == scheduleId || snapshot.Mode == DeviceState.Loading)
        {
            return pending
                ? Uncertain("Дождитесь выхода устройства из режима загрузки и повторите сверку.")
                : Failure(CommandAnswerCode.InvalidMode, "Сверьте действующее расписание и режим устройства перед установкой.");
        }

        if (!IsCurrent(session))
        {
            return SessionChanged();
        }

        if (!pending)
        {
            // Freeze the exact version before it can be transmitted, including across restart.
            await _scheduleStorage.SetInstallationPendingAsync(scheduleId, pending: true);
            draft = await _scheduleStorage.GetScheduleAsync(scheduleId);
        }

        if (draft is null || draft.Entries.Count == 0 || draft.Entries.Any(entry => entry.CellId is null)
            || !IsCurrent(session))
        {
            if (!pending)
            {
                await _scheduleStorage.SetInstallationPendingAsync(scheduleId, pending: false);
            }

            return !IsCurrent(session) ? SessionChanged()
                : Failure(CommandAnswerCode.InvalidData, "Черновик не содержит готового плана загрузки.");
        }

        var entries = draft.Entries.Select(entry => new DeviceScheduleEntry(entry.CellId!.Value, entry.AppointmentTime)).ToArray();
        var result = await SendAsync(session!, token => _api.SetScheduleAsync(scheduleId, entries, token),
            state => IsInstalled(state, scheduleId), ct, distinguishUnsent: !pending);
        if (result.IsSuccess)
        {
            return await ActivateAsync(scheduleId);
        }

        if (!pending && !result.IsStateUncertain)
        {
            await _scheduleStorage.SetInstallationPendingAsync(scheduleId, pending: false);
        }
        else if (pending && !result.IsStateUncertain)
        {
            // Even a rejection of the replay can mean the first SET won the race.
            var (updated, _) = await ReadFreshAsync(session, ct);
            if (updated is not null && IsInstalled(updated, scheduleId))
            {
                return await ActivateAsync(scheduleId);
            }

            return Uncertain(result.Error + " Первая отправка не согласована: версия остаётся защищённой.");
        }

        return result;
    }

    public async Task<OperationResult> BeginLoadingAsync(long scheduleId, CancellationToken ct = default)
    {
        var session = _session.Current;
        var (before, error) = await ReadFreshAsync(session, ct);
        if (error is not null)
        {
            return error;
        }

        if (before!.ScheduleId != scheduleId || before.Mode is not (DeviceState.AwaitingLoading or DeviceState.Loading))
        {
            return WrongCycle();
        }

        if (before.Mode == DeviceState.AwaitingLoading)
        {
            var result = await SendAsync(session!, token => _api.StartLoadingAsync(scheduleId, token),
                state => Matches(state, scheduleId, DeviceState.Loading), ct);
            if (!result.IsSuccess)
            {
                return result;
            }
        }

        return await SynchronizeTimeAsync(LocalTime(), ct);
    }

    public async Task<OperationResult> SynchronizeTimeAsync(DateTime currentTime, CancellationToken ct = default)
    {
        var session = _session.Current;
        var (before, error) = await ReadFreshAsync(session, ct);
        if (error is not null)
        {
            return error;
        }

        if (before is not { Mode: DeviceState.Loading, ScheduleId: { } id })
        {
            return WrongCycle();
        }

        return await SendAsync(session!, token => _api.SetDeviceTimeAsync(currentTime, token),
            state => !before.TimeSynchronized && Matches(state, id, DeviceState.Loading) && state.TimeSynchronized, ct);
    }

    public async Task<OperationResult> SelectEntryAsync(long entryId, CancellationToken ct = default)
    {
        var session = _session.Current;
        var entry = await _scheduleStorage.GetIntakeEntryAsync(entryId);
        var active = await _scheduleStorage.GetCurrentScheduleAsync();
        if (entry?.CellId is not { } cell || active?.Id != entry.ScheduleId)
        {
            return Failure(CommandAnswerCode.InvalidData, "Порция не относится к активному расписанию.");
        }

        var (state, error) = await ReadFreshAsync(session, ct);
        if (error is not null)
        {
            return error;
        }

        if (!Matches(state!, entry.ScheduleId, DeviceState.Loading))
        {
            return WrongCycle();
        }

        if (state!.SelectedCellId == cell)
        {
            return Success();
        }

        return await SendAsync(session!, token => _api.SelectLoadingCellAsync(entry.ScheduleId, cell, token),
            updated => Matches(updated, entry.ScheduleId, DeviceState.Loading) && updated.SelectedCellId == cell, ct);
    }

    public async Task ConfirmLoadedAsync(long entryId, CancellationToken ct = default)
    {
        var entry = await _scheduleStorage.GetIntakeEntryAsync(entryId);
        if (entry?.CellId is not { } cell)
        {
            throw new InvalidOperationException("Порция не имеет назначенной ячейки.");
        }

        var (state, error) = await ReadFreshAsync(_session.Current, ct);
        if (error is not null)
        {
            throw new InvalidOperationException(error.Error);
        }

        if (!Matches(state!, entry.ScheduleId, DeviceState.Loading)
            || state!.LoadingOpenedCells?.Contains(cell) != true
            || cell < 1 || cell > state.CellsStates.Count || state.CellsStates[cell - 1] != CellState.Locked)
        {
            throw new InvalidOperationException("Перед подтверждением откройте и закройте ячейку в режиме загрузки.");
        }

        await _scheduleStorage.ConfirmLoadedAsync(entryId);
    }

    public async Task<LoadingProgress> GetLoadingProgressAsync(long scheduleId, CancellationToken ct = default)
    {
        var (state, error) = await ReadFreshAsync(_session.Current, ct);
        if (error is not null)
        {
            throw new InvalidOperationException(error.Error);
        }

        if (state!.ScheduleId != scheduleId || state.Mode is not (DeviceState.Loading or DeviceState.AwaitingLoading))
        {
            throw new InvalidOperationException("Прогресс этого расписания не доступен в текущем режиме.");
        }

        return await BuildProgressAsync(state, scheduleId);
    }

    public async Task<OperationResult> CompleteLoadingAsync(
        long scheduleId, bool allowIncomplete, CancellationToken ct = default)
    {
        var session = _session.Current;
        var (state, error) = await ReadFreshAsync(session, ct);
        if (error is not null)
        {
            return error;
        }

        if (Matches(state!, scheduleId, DeviceState.Execution))
        {
            return Success();
        }

        if (!Matches(state!, scheduleId, DeviceState.Loading) || !state!.TimeSynchronized)
        {
            return Failure(CommandAnswerCode.InvalidMode, "Перед завершением загрузки синхронизируйте часы устройства.");
        }

        var schedule = await _scheduleStorage.GetCurrentScheduleAsync();
        if (schedule?.Id != scheduleId)
        {
            return WrongCycle();
        }

        var progress = await BuildProgressAsync(state, scheduleId);
        if (!allowIncomplete && schedule.Entries.Any(entry => entry.CellId is not { } cell
            || !progress.OpenedCellIds.Contains(cell) || !progress.ConfirmedEntryIds.Contains(entry.Id)))
        {
            return Failure(CommandAnswerCode.InvalidData, "Подтвердите неполную загрузку отдельно.");
        }

        return await SendAsync(session!, token => _api.CompleteLoadingAsync(scheduleId, token),
            updated => Matches(updated, scheduleId, DeviceState.Execution), ct);
    }

    public async Task<OperationResult> CancelLoadingAsync(long scheduleId, CancellationToken ct = default)
    {
        var session = _session.Current;
        var (state, error) = await ReadFreshAsync(session, ct);
        if (error is not null)
        {
            return error;
        }

        if (Matches(state!, scheduleId, DeviceState.AwaitingLoading))
        {
            return Success();
        }

        if (!Matches(state!, scheduleId, DeviceState.Loading))
        {
            return WrongCycle();
        }

        return await SendAsync(session!, token => _api.CancelLoadingAsync(scheduleId, token),
            updated => Matches(updated, scheduleId, DeviceState.AwaitingLoading), ct);
    }

    public async Task<OperationResult> FinishScheduleAsync(long scheduleId, CancellationToken ct = default)
    {
        var active = await _scheduleStorage.GetCurrentScheduleAsync();
        if (active?.Id != scheduleId)
        {
            return WrongCycle();
        }

        var session = _session.Current;
        var (state, error) = await ReadFreshAsync(session, ct);
        if (error is not null)
        {
            return error;
        }

        if (state!.Mode != DeviceState.Idle)
        {
            if (state.ScheduleId != scheduleId || state.Mode is not (DeviceState.Execution or DeviceState.AwaitingLoading))
            {
                return WrongCycle();
            }

            var result = await SendAsync(session!, token => _api.FinishScheduleAsync(scheduleId, token),
                updated => updated.Mode == DeviceState.Idle && updated.ScheduleId is null, ct);
            if (!result.IsSuccess)
            {
                return result;
            }
        }

        try
        {
            await _scheduleStorage.FinishScheduleAsync(scheduleId, closedAt: null);
            return Success();
        }
        catch (Exception)
        {
            return Uncertain("На устройстве цикл закрыт. Повторите сверку, чтобы сохранить историю клиента.");
        }
    }

    private async Task<LoadingProgress> BuildProgressAsync(DeviceStateInfo state, long id) =>
        new(id, state.SelectedCellId, state.LoadingOpenedCells ?? [],
            await _scheduleStorage.GetLoadingConfirmationsAsync(id), state.TimeSynchronized);

    private async Task<OperationResult> ActivateAsync(long scheduleId)
    {
        try
        {
            // The response establishes the new schedule, but not the old cycle's virtual closing time.
            await _scheduleStorage.ActivateScheduleAsync(scheduleId, replacedAt: null);
            return Success();
        }
        catch (Exception)
        {
            return Uncertain("Устройство установило план. Повторите сверку для локальной активации.");
        }
    }

    private async Task<(DeviceStateInfo? State, OperationResult? Error)> ReadFreshAsync(
        Session? session, CancellationToken ct)
    {
        if (!IsCurrent(session))
        {
            return (null, SessionChanged());
        }

        try
        {
            var reply = await _deviceState.RefreshAsync(ct);
            if (!IsCurrent(session))
            {
                return (null, SessionChanged());
            }

            if (reply.Code == CommandAnswerCode.InvalidToken)
            {
                await _auth.InvalidateSessionAsync(session!);
                return (null, SessionChanged());
            }

            if (reply.Code != CommandAnswerCode.Success || reply.Data is null || _deviceState.IsStale)
            {
                return (null, Failure(reply.Code, "Не удалось получить актуальное состояние устройства."));
            }

            return (reply.Data, null);
        }
        catch (Exception failure) when (IsTransportFailure(failure))
        {
            return (null, Failure(null, "Устройство недоступно. Локальные данные доступны."));
        }
    }

    private async Task<OperationResult> SendAsync(
        Session session, Func<CancellationToken, Task<DeviceReply>> send,
        Func<DeviceStateInfo, bool> confirms, CancellationToken ct, bool distinguishUnsent = false)
    {
        if (!IsCurrent(session))
        {
            return SessionChanged();
        }

        try
        {
            var reply = await send(ct);
            _deviceState.MarkStale();
            if (!IsCurrent(session))
            {
                return Uncertain("Сессия сменилась во время команды. Сначала сверьте состояние устройства.");
            }

            if (reply.Code == CommandAnswerCode.Success)
            {
                return Success();
            }

            if (reply.Code == CommandAnswerCode.InvalidToken)
            {
                await _auth.InvalidateSessionAsync(session);
                return SessionChanged();
            }

            if (reply.Code != CommandAnswerCode.Error)
            {
                return Failure(reply.Code, reply.Code switch
                {
                    CommandAnswerCode.CellOpen => "Закройте открытую ячейку.",
                    CommandAnswerCode.InvalidMode => "Команда недоступна в текущем режиме устройства.",
                    CommandAnswerCode.Busy => "Устройство занято. Сверьте его состояние перед повторной попыткой.",
                    _ => "Устройство отклонило параметры команды."
                });
            }
        }
        catch (HttpRequestException failure) when (
            distinguishUnsent && failure.HttpRequestError == HttpRequestError.NameResolutionError)
        {
            _deviceState.MarkStale();
            return Failure(null, "Адрес устройства не разрешён. Запрос не был отправлен.");
        }
        catch (Exception failure) when (IsTransportFailure(failure))
        {
            _deviceState.MarkStale();
        }

        var (updated, _) = await ReadFreshAsync(session, ct);
        return updated is not null && confirms(updated)
            ? Success()
            : Uncertain("Результат команды не подтверждён. Сверьте состояние устройства перед следующей операцией.");
    }

    private bool IsCurrent(Session? session) => session is not null && ReferenceEquals(session, _session.Current);

    private static bool IsTransportFailure(Exception failure) =>
        failure is HttpRequestException or TimeoutException or IOException or InvalidDataException;

    private static bool IsInstalled(DeviceStateInfo state, long id) =>
        state.ScheduleId == id && state.Mode is DeviceState.AwaitingLoading or DeviceState.Loading or DeviceState.Execution;

    private static bool Matches(DeviceStateInfo state, long id, DeviceState mode) =>
        state.ScheduleId == id && state.Mode == mode;

    private static DateTime LocalTime() => DateTime.SpecifyKind(DateTime.Now, DateTimeKind.Unspecified);

    private static OperationResult Success() => new(CommandAnswerCode.Success, true, false, null);

    private static OperationResult Failure(CommandAnswerCode? code, string message) => new(code, false, false, message);

    private static OperationResult Uncertain(string message) => new(null, false, true, message);

    private static OperationResult WrongCycle() =>
        Failure(CommandAnswerCode.InvalidMode, "Действующее расписание или режим устройства изменились.");

    private static OperationResult SessionChanged() =>
        Failure(CommandAnswerCode.InvalidToken, "Сессия недействительна. Войдите в устройство.");
}
