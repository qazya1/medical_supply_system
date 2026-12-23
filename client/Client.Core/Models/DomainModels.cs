namespace Client.Core;

public sealed record Session(string Login, string Token, DateTimeOffset ExpiresAt);

public sealed record MedicationDose(string Name, int TabletCount);

public sealed record TemplateEntry(int DayOffset, TimeOnly Time, List<MedicationDose> Doses);

public sealed class Schedule
{
    public long Id { get; set; }
    public ScheduleLifecycle Status { get; set; }
    public bool InstallationPending { get; set; }
    public List<ScheduleEntry> Entries { get; set; } = [];
}

public sealed class ScheduleEntry
{
    public long Id { get; set; }
    public long ScheduleId { get; set; }
    public DateTime AppointmentTime { get; set; }
    public int? CellId { get; set; }
    public List<MedicationDose> Doses { get; set; } = [];
    public ActualIntakeStatus ActualStatus { get; set; }
}

public sealed class ScheduleTemplate
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public List<TemplateEntry> Entries { get; set; } = [];
}
