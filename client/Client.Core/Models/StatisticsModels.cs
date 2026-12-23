namespace Client.Core;

public sealed record IntakeTotals(int Planned, int Taken, int NotTaken);

public sealed record DailyStats(DateOnly Date, int Planned, int Taken, int NotTaken);

public sealed record MedicationStats(string MedicationName, int Planned, int Taken, int NotTaken);

public sealed record StatisticsResult(
    IntakeTotals Summary,
    IReadOnlyList<DailyStats> Daily,
    IReadOnlyList<MedicationStats> ByMedication,
    IReadOnlyList<IntakeDetails> History);

public sealed record StatisticsFilter(DateTime? From, DateTime? To, long? ScheduleId, string? MedicationName);

public sealed record IntakeDetails(
    ScheduleEntry Entry,
    long ScheduleId,
    DateTime? FirstOpenedAt,
    TimeSpan? Deviation,
    AccessEvidence AccessEvidence,
    IReadOnlyList<DeviceEvent> Events);
