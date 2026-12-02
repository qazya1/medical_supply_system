namespace MedicationSystem.Shared;

public enum UserRole { Doctor, Nurse, Patient }
public enum CellState { Blocked, Unlocked, Opened }
public enum AccessMode { None, Loading, Intake, Direct }
public enum DeviceCommandType { Unlock, Lock, LockAll }
public enum ResultCode { Success, InvalidCredentials, IncorrectData, NoRights, NotFound, Conflict, TooEarly, NotLoaded, CellBusy, StateUnconfirmed, DayTransitionPending }

public sealed record Response<T>(ResultCode Result, T? Data = default, string? Message = null);
public sealed record LoginRequest(string Phone, string Password);
public sealed record AuthData(int UserId, string Name, UserRole Role, string AccessToken, string RefreshToken);
public sealed record RefreshRequest(int UserId, string RefreshToken);
public sealed record PatientCreateRequest(string Phone, string FirstName, string LastName, string? Patronymic, string Password);
public sealed record PatientInfo(int Id, string Phone, string FirstName, string LastName, string? Patronymic, int DoctorId, int? NurseId, int[] DeviceIds);
public sealed record NurseInfo(int Id, string Name);
public sealed record CellInfo(int Id, CellState State, bool IsStateUnconfirmed);
public sealed record DeviceCommand(Guid CommandId, int DeviceId, int CellId, DeviceCommandType Type, bool AllowSwitch = false, Guid OperationId = default);
public sealed record DeviceCommandResult(Guid CommandId, int DeviceId, int CellId, bool Success, string? Error, IReadOnlyList<CellInfo> Cells, DateTimeOffset OccurredAt = default);
public sealed record CellStateChangedEvent(Guid EventId, int DeviceId, int CellId, CellState State, DateTimeOffset OccurredAt);
public sealed record DeviceInfo(int Id, IReadOnlyList<CellInfo> Cells);
public sealed record DrugInfo(int Id, string Name);
public sealed record ScheduleUnitData(int DrugId, decimal Dose, int DeviceId, int CellId, TimeOnly PlannedTime);
public sealed record ScheduleData(TimeOnly LoadingTime, IReadOnlyList<ScheduleUnitData> Units);
public sealed record ScheduleTaskInfo(int Id, int DrugId, string DrugName, decimal Dose, int DeviceId, int CellId, DateTimeOffset PlannedTime, bool IsCompleted);
public sealed record UnlockRequest(int DeviceId, int CellId);
public sealed record CommandAccepted(Guid CommandId, string Status, Guid? OperationId = null);
public sealed record ManualCellRequest(int CellId, bool Open);
public sealed record LoadingInfo(int Id, int PatientId, DateOnly Date, DateTimeOffset PlannedTime, int RequiredCount, int LoadedCount, bool IsCompleted, IReadOnlyList<ScheduleTaskInfo> Tasks);
public sealed record IntakeConfirmation(int TaskId, bool Taken);
public sealed record YesterdayTaskInfo(int Id, int DrugId, string DrugName, decimal Dose, DateTimeOffset PlannedTime, DateTimeOffset? ActualTime, bool PresumedIntake, bool? Confirmed);
public sealed record YesterdayIntakes(DateOnly Date, bool LoadingCompleted, IReadOnlyList<YesterdayTaskInfo> Tasks);
public sealed record YesterdayReportRequest(DateOnly Date, IReadOnlyList<IntakeConfirmation> Confirmations);
public sealed record ArchiveInfo(DateOnly Date, int DrugId, string DrugName, bool PresumedIntake, bool? Confirmed, bool IsReviewed, DateTimeOffset? ActualTime);
public sealed record NotificationData(Guid EventId, string Type, string Message, DateTimeOffset CreatedAt);
public sealed record DemoClockRequest(double Minutes);

