namespace MedicationSystem.Server.Domain;

public abstract class User
{
    public int Id { get; set; }
    public string Phone { get; set; } = string.Empty;
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string? Patronymic { get; set; }
    public string FullNameNormalized { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string Salt { get; set; } = string.Empty;
    public string? RefreshTokenHash { get; set; }
    public DateTimeOffset? RefreshTokenExpiresAt { get; set; }
}
public sealed class Doctor : User { public List<Patient> Patients { get; set; } = []; }
public sealed class Nurse : User { public List<Patient> Patients { get; set; } = []; }
public sealed class Patient : User
{
    public int DoctorId { get; set; }
    public Doctor? Doctor { get; set; }
    public int? NurseId { get; set; }
    public Nurse? Nurse { get; set; }
    public TimeSpan Offset { get; set; }
    public List<Device> Devices { get; set; } = [];
    public Schedule? Schedule { get; set; }
}
public sealed class Device { public int Id { get; set; } public int? PatientId { get; set; } public Patient? Patient { get; set; } public List<Cell> Cells { get; set; } = []; }
public sealed class Cell { public int Id { get; set; } public int DeviceId { get; set; } public Device? Device { get; set; } public MedicationSystem.Shared.CellState State { get; set; } public MedicationSystem.Shared.AccessMode Mode { get; set; } public bool IsStateUnconfirmed { get; set; } }
public sealed class Drug { public int Id { get; set; } public string Name { get; set; } = string.Empty; }
public sealed class Schedule { public int Id { get; set; } public int PatientId { get; set; } public Patient? Patient { get; set; } public TimeOnly LoadingTime { get; set; } public List<ScheduleUnit> Units { get; set; } = []; }
public sealed class ScheduleUnit { public int Id { get; set; } public int ScheduleId { get; set; } public Schedule? Schedule { get; set; } public int DrugId { get; set; } public Drug? Drug { get; set; } public decimal Dose { get; set; } public int DeviceId { get; set; } public int CellId { get; set; } public TimeOnly PlannedTime { get; set; } }

public sealed class DailyRun { public DateOnly Date { get; set; } }
public sealed class UserNotification { public Guid EventId { get; set; } public int RecipientUserId { get; set; } public string Type { get; set; } = string.Empty; public string Message { get; set; } = string.Empty; public DateTimeOffset CreatedAt { get; set; } public DateTimeOffset? AcknowledgedAt { get; set; } }
public sealed class DirectAccessLog { public int Id { get; set; } public Guid OperationId { get; set; } public int DoctorId { get; set; } public int PatientId { get; set; } public int DeviceId { get; set; } public int CellId { get; set; } public DateTimeOffset UnlockedAt { get; set; } public DateTimeOffset? OpenedAt { get; set; } public DateTimeOffset? ClosedAt { get; set; } public DateTimeOffset? LockedAt { get; set; } }
public abstract class DailyTask { public int Id { get; set; } public int PatientId { get; set; } public DateOnly Date { get; set; } public DateTimeOffset PlannedTime { get; set; } public bool IsCompleted { get; set; } public bool ReminderSent { get; set; } }
public sealed class ScheduleTask : DailyTask { public int DrugId { get; set; } public string DrugName { get; set; } = string.Empty; public decimal Dose { get; set; } public int DeviceId { get; set; } public int CellId { get; set; } public DateTimeOffset? ActualTime { get; set; } public bool PresumedIntake { get; set; } public bool? Confirmed { get; set; } }
public sealed class ScheduleLoadingTask : DailyTask { public DateTimeOffset? CompletedAt { get; set; } public bool OverdueNotified { get; set; } public List<LoadingTaskCell> RequiredCells { get; set; } = []; }
public sealed class LoadingTaskCell { public int LoadingTaskId { get; set; } public ScheduleLoadingTask? LoadingTask { get; set; } public int DeviceId { get; set; } public int CellId { get; set; } public bool IsLoaded { get; set; } }
public sealed class ScheduleArchiveUnit { public int Id { get; set; } public int PatientId { get; set; } public DateOnly Date { get; set; } public int DrugId { get; set; } public string DrugName { get; set; } = string.Empty; public bool PresumedIntake { get; set; } public bool? Confirmed { get; set; } public bool IsReviewed { get; set; } public DateTimeOffset? ActualTime { get; set; } }
