namespace Client.Infrastructure;

public sealed class DeviceSettingsEntity
{
    public int Id { get; set; } = 1;
    public int? CellCount { get; set; }
    public SessionEntity? Session { get; set; }
}

public sealed class SessionEntity
{
    public int SettingsId { get; set; } = 1;
    public string Login { get; set; } = "";
    public byte[] ProtectedToken { get; set; } = [];
    public DateTimeOffset ExpiresAt { get; set; }
}

public sealed class ScheduleTemplateEntity
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public List<TemplateEntryEntity> Entries { get; set; } = [];
}

public sealed class TemplateEntryEntity
{
    public long Id { get; set; }
    public long TemplateId { get; set; }
    public int Position { get; set; }
    public int DayOffset { get; set; }
    public TimeOnly Time { get; set; }
    public List<TemplateDoseEntity> Doses { get; set; } = [];
}

public sealed class TemplateDoseEntity
{
    public long TemplateEntryId { get; set; }
    public int Position { get; set; }
    public string Name { get; set; } = "";
    public int TabletCount { get; set; }
}

public sealed class DeviceEventEntity
{
    public long EventId { get; set; }
    public string EventType { get; set; } = "";
    public DateTime OccurredAt { get; set; }
    public long? ScheduleId { get; set; }
    public string DeviceMode { get; set; } = "";
    public int? CellId { get; set; }
    public string? ErrorCode { get; set; }
}
