namespace Client.Core;

public sealed class StatisticsManager
{
    private readonly IScheduleStorage _scheduleStorage;
    private readonly IEventStorage _eventStorage;

    public StatisticsManager(IScheduleStorage scheduleStorage, IEventStorage eventStorage)
    {
        _scheduleStorage = scheduleStorage;
        _eventStorage = eventStorage;
    }

    public async Task<StatisticsResult> GetStatisticsAsync(StatisticsFilter filter)
    {
        var now = DateTime.Now;
        var entries = await _scheduleStorage.ReadHistoryAsync(filter);
        IReadOnlyList<DeviceEvent> events = entries.Any(entry => entry.CellId.HasValue)
            ? await _eventStorage.ReadEventsAsync(filter.ScheduleId, null)
            : [];
        var byCell = events.Where(item => item.ScheduleId.HasValue && item.CellId.HasValue)
            .OrderBy(item => item.OccurredAt).ThenBy(item => item.EventId)
            .ToLookup(item => (item.ScheduleId, item.CellId));

        var history = entries.Select(entry => Describe(entry, byCell[(entry.ScheduleId, entry.CellId)].ToArray(), now))
            .ToArray();
        var counted = history.Where(item => !item.IsUpcoming
            && item.Entry.ActualStatus != ActualIntakeStatus.Cancelled).ToArray();

        var summary = new IntakeTotals(
            counted.Length,
            counted.Count(item => item.Entry.ActualStatus == ActualIntakeStatus.Taken),
            counted.Count(item => item.Entry.ActualStatus == ActualIntakeStatus.NotTaken),
            counted.Count(item => item.Entry.ActualStatus == ActualIntakeStatus.Unknown
                && item.AccessEvidence == AccessEvidence.AccessRegistered),
            counted.Count(item => item.Entry.ActualStatus == ActualIntakeStatus.Unknown
                && item.AccessEvidence != AccessEvidence.AccessRegistered));

        var daily = counted.GroupBy(item => DateOnly.FromDateTime(item.Entry.AppointmentTime))
            .OrderBy(group => group.Key)
            .Select(group => new DailyStats(group.Key, group.Count(),
                group.Count(item => item.Entry.ActualStatus == ActualIntakeStatus.Taken),
                group.Count(item => item.Entry.ActualStatus == ActualIntakeStatus.NotTaken)))
            .ToArray();

        var medication = filter.MedicationName?.Trim();
        var byMedication = counted.SelectMany(item => item.Entry.Doses.Select(dose =>
                (Name: dose.Name.Trim(), Count: (long)dose.TabletCount, Status: item.Entry.ActualStatus)))
            .Where(dose => string.IsNullOrEmpty(medication)
                || string.Equals(dose.Name, medication, StringComparison.OrdinalIgnoreCase))
            .GroupBy(dose => dose.Name, StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
            .Select(group => new MedicationStats(group.Key, group.Sum(dose => dose.Count),
                group.Where(dose => dose.Status == ActualIntakeStatus.Taken).Sum(dose => dose.Count),
                group.Where(dose => dose.Status == ActualIntakeStatus.NotTaken).Sum(dose => dose.Count),
                group.Where(dose => dose.Status == ActualIntakeStatus.Unknown).Sum(dose => dose.Count)))
            .ToArray();

        return new StatisticsResult(summary, daily, byMedication, history);
    }

    public async Task<IntakeDetails> GetIntakeDetailsAsync(long entryId)
    {
        var entry = await _scheduleStorage.GetIntakeEntryAsync(entryId);
        if (entry is null || (await _scheduleStorage.GetScheduleAsync(entry.ScheduleId))?.Status
            is not (ScheduleLifecycle.Active or ScheduleLifecycle.Finished or ScheduleLifecycle.Replaced))
        {
            throw new InvalidOperationException("Порция отсутствует в истории расписаний.");
        }

        var events = entry.CellId is { } cellId
            ? await _eventStorage.ReadEventsAsync(entry.ScheduleId, cellId)
            : [];
        return Describe(entry, events.OrderBy(item => item.OccurredAt).ThenBy(item => item.EventId).ToArray(), DateTime.Now);
    }

    private static IntakeDetails Describe(ScheduleEntry entry, IReadOnlyList<DeviceEvent> events, DateTime now)
    {
        var openings = events.Where(item => item.EventType == DeviceEventType.CellOpened
            && item.DeviceMode == DeviceState.Execution).ToArray();
        var firstOpenedAt = openings.FirstOrDefault()?.OccurredAt;
        var evidence = firstOpenedAt.HasValue ? AccessEvidence.AccessRegistered
            : entry.CellId.HasValue ? AccessEvidence.NoOpeningRegistered : AccessEvidence.Unknown;
        return new IntakeDetails(entry, entry.ScheduleId, firstOpenedAt,
            firstOpenedAt - entry.AppointmentTime, evidence, events, openings.Length, entry.AppointmentTime > now);
    }
}
