using System.Text.Json;
using Client.Core;
using Microsoft.EntityFrameworkCore;

namespace Client.Infrastructure;

public sealed class EventStorage : IEventStorage
{
    private readonly LocalDatabase _database;

    public EventStorage(LocalDatabase database)
    {
        _database = database;
    }

    public async Task<IReadOnlyList<DeviceEvent>> SaveEventsAsync(IReadOnlyList<DeviceEvent> events)
    {
        if (events.Count == 0)
        {
            return [];
        }

        await using var db = _database.CreateContext();
        await using var transaction = await db.Database.BeginTransactionAsync().ConfigureAwait(false);
        var ids = events.Select(item => item.EventId).Distinct().ToArray();
        var existing = await db.Set<DeviceEventEntity>()
            .Where(item => ids.Contains(item.EventId))
            .Select(item => item.EventId)
            .ToListAsync().ConfigureAwait(false);
        var known = new HashSet<long>(existing);
        var added = new List<DeviceEvent>();

        foreach (var item in events)
        {
            if (!known.Add(item.EventId))
            {
                continue;
            }

            db.Add(new DeviceEventEntity
            {
                EventId = item.EventId,
                EventType = Format(item.EventType),
                OccurredAt = item.OccurredAt,
                ScheduleId = item.ScheduleId,
                DeviceMode = Format(item.DeviceMode),
                CellId = item.CellId,
                ErrorCode = item.ErrorCode
            });
            added.Add(item);
        }

        await db.SaveChangesAsync().ConfigureAwait(false);
        foreach (var item in added)
        {
            if (item is
                {
                    EventType: DeviceEventType.CellOpened, DeviceMode: DeviceState.Execution,
                    ScheduleId: { } scheduleId, CellId: { } cellId
                } && item.OccurredAt.Kind == DateTimeKind.Unspecified)
            {
                await db.Set<ScheduleEntry>().Where(entry =>
                    entry.ScheduleId == scheduleId && entry.CellId == cellId
                    && entry.ActualStatus == ActualIntakeStatus.Cancelled
                    && db.Set<Schedule>().Any(schedule => schedule.Id == scheduleId
                        && EF.Property<DateTime?>(schedule, "ClosedAt") > item.OccurredAt))
                    .ExecuteUpdateAsync(setters =>
                        setters.SetProperty(entry => entry.ActualStatus, ActualIntakeStatus.Unknown))
                    .ConfigureAwait(false);
            }
        }

        await transaction.CommitAsync().ConfigureAwait(false);
        return added;
    }

    public async Task<IReadOnlyList<DeviceEvent>> ReadEventsAsync(long? scheduleId, int? cellId)
    {
        await using var db = _database.CreateContext();
        var query = db.Set<DeviceEventEntity>().AsNoTracking();
        if (scheduleId is not null)
        {
            query = query.Where(item => item.ScheduleId == scheduleId);
        }

        if (cellId is not null)
        {
            query = query.Where(item => item.CellId == cellId);
        }

        var rows = await query.OrderBy(item => item.EventId).ToListAsync().ConfigureAwait(false);
        return rows.Select(item => new DeviceEvent(
            item.EventId, Parse<DeviceEventType>(item.EventType), item.OccurredAt,
            item.ScheduleId, Parse<DeviceState>(item.DeviceMode), item.CellId, item.ErrorCode)).ToArray();
    }

    private static string Format<T>(T value) where T : struct, Enum =>
        JsonNamingPolicy.SnakeCaseUpper.ConvertName(value.ToString());

    private static T Parse<T>(string text) where T : struct, Enum =>
        Enum.GetValues<T>().Single(value => Format(value) == text);
}
