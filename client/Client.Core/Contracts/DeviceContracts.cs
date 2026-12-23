namespace Client.Core;

public sealed record DeviceReply(CommandAnswerCode Code);

public sealed record DeviceReply<T>(CommandAnswerCode Code, T? Data = default);

public sealed record AuthResult(CommandAnswerCode Code, int? CellCount, bool PasswordChangeRequired);

public sealed record AuthData(string? Token, DateTimeOffset? ExpiresAt, int? CellCount);

public sealed record DeviceScheduleEntry(int CellId, DateTime AppointmentTime);

public sealed record DeviceStateInfo(
    DeviceState Mode,
    long? ScheduleId,
    IReadOnlyList<CellState> CellsStates,
    int? SelectedCellId,
    IReadOnlyList<int>? LoadingOpenedCells,
    bool TimeSynchronized);

public sealed record DeviceEvent(
    long EventId,
    DeviceEventType EventType,
    DateTime OccurredAt,
    long? ScheduleId,
    DeviceState DeviceMode,
    int? CellId,
    string? ErrorCode);

public sealed record OperationResult(
    CommandAnswerCode? Code,
    bool IsSuccess,
    bool IsStateUncertain,
    string? Error);

public sealed record ValidationResult(IReadOnlyList<string> Errors);

public sealed record LoadingProgress(
    long ScheduleId,
    int? SelectedCellId,
    IReadOnlyList<int> OpenedCellIds,
    IReadOnlyList<long> ConfirmedEntryIds,
    bool TimeSynchronized);
