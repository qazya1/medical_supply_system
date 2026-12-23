namespace Client.Core;

public enum CommandType { Login, ChangePassword, GetDeviceState, SetSchedule, FinishSchedule, StartLoading, SetDeviceTime, SelectLoadingCell, CompleteLoading, CancelLoading, GetEvents, AcknowledgeEvents }
public enum CommandAnswerCode { Success, PasswordChangeRequired, InvalidCredentials, InvalidToken, ConfirmationTimeout, InvalidMode, InvalidData, CellOpen, Busy, Error }
public enum DeviceState { Idle, Execution, Loading, AwaitingLoading }
public enum CellState { Locked, Unlocked, Opened }
public enum DeviceEventType { CellUnlocked, CellOpened, CellClosed, CellLocked, IntakeDue, LoadingRequired, DeviceError }
public enum ScheduleLifecycle { Draft, Active, Finished, Replaced }
public enum ActualIntakeStatus { Unknown, Taken, NotTaken, Cancelled }
public enum AccessEvidence { AccessRegistered, NoOpeningRegistered, Unknown }
public sealed record DeviceReply(CommandAnswerCode Code);
public sealed record DeviceReply<T>(CommandAnswerCode Code, T? Data = default);
public sealed record Session(string Login, string Token, DateTimeOffset ExpiresAt);
public sealed record AuthResult(CommandAnswerCode Code, int? CellCount, bool PasswordChangeRequired);
public sealed record AuthData(string? Token, DateTimeOffset? ExpiresAt, int? CellCount);
public sealed record DeviceScheduleEntry(int CellId, DateTime AppointmentTime);
public sealed record DeviceStateInfo(DeviceState Mode, long? ScheduleId, IReadOnlyList<CellState> CellsStates, int? SelectedCellId, IReadOnlyList<int>? LoadingOpenedCells, bool TimeSynchronized);
public sealed record DeviceEvent(long EventId, DeviceEventType EventType, DateTime OccurredAt, long? ScheduleId, DeviceState DeviceMode, int? CellId, string? ErrorCode);
public sealed record OperationResult(CommandAnswerCode? Code, bool IsSuccess, bool IsStateUncertain, string? Error);
public sealed record MedicationDose(string Name, int TabletCount);
public sealed record TemplateEntry(int DayOffset, TimeOnly Time, List<MedicationDose> Doses);
public sealed record IntakeTotals(int Planned, int Taken, int NotTaken);
public sealed record DailyStats(DateOnly Date, int Planned, int Taken, int NotTaken);
public sealed record MedicationStats(string MedicationName, int Planned, int Taken, int NotTaken);
public sealed record StatisticsResult(IntakeTotals Summary, IReadOnlyList<DailyStats> Daily, IReadOnlyList<MedicationStats> ByMedication, IReadOnlyList<IntakeDetails> History);
public sealed record ClientMessage(long MessageId, string? ClientSessionToken, CommandType Command, System.Text.Json.JsonElement? Data);
public sealed record ClientAnswer(long MessageId, CommandAnswerCode Result, System.Text.Json.JsonElement? Data);
public sealed class Schedule { public long Id { get; set; } public ScheduleLifecycle Status { get; set; } public List<ScheduleEntry> Entries { get; set; } = []; }
public sealed class ScheduleEntry { public long Id { get; set; } public long ScheduleId { get; set; } public DateTime AppointmentTime { get; set; } public int? CellId { get; set; } public List<MedicationDose> Doses { get; set; } = []; public ActualIntakeStatus ActualStatus { get; set; } }
public sealed class ScheduleTemplate { public long Id { get; set; } public string Name { get; set; } = ""; public List<TemplateEntry> Entries { get; set; } = []; }
public sealed record ValidationResult(IReadOnlyList<string> Errors);
public sealed record LoadingProgress(long ScheduleId, int? SelectedCellId, IReadOnlyList<int> OpenedCellIds, IReadOnlyList<long> ConfirmedEntryIds, bool TimeSynchronized);
public sealed record StatisticsFilter(DateTime? From, DateTime? To, long? ScheduleId, string? MedicationName);
public sealed record IntakeDetails(ScheduleEntry Entry, long ScheduleId, DateTime? FirstOpenedAt, TimeSpan? Deviation, AccessEvidence AccessEvidence, IReadOnlyList<DeviceEvent> Events);
