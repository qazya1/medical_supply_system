namespace Client.Core;

public sealed record IntakeTotals(
    int Planned, int Taken, int NotTaken, int UnknownWithAccess, int UnknownWithoutConfirmedAccess);

public sealed record DailyStats(DateOnly Date, int Planned, int Taken, int NotTaken);

public sealed record MedicationStats(
    string MedicationName, long Planned, long Taken, long NotTaken, long Unknown);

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
    IReadOnlyList<DeviceEvent> Events,
    int OpeningCount,
    bool IsUpcoming)
{
    public int RepeatedOpeningCount => Math.Max(0, OpeningCount - 1);
}
