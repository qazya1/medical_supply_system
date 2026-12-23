using System.Linq.Expressions;
using Client.Core;
using Microsoft.EntityFrameworkCore;

namespace Client.Infrastructure;

public sealed class ScheduleStorage : IScheduleStorage
{
    private readonly LocalDatabase _database;

    public ScheduleStorage(LocalDatabase database)
    {
        _database = database;
    }

    public Task<Schedule?> GetCurrentScheduleAsync() => ReadAsync(item => item.Status == ScheduleLifecycle.Active);

    public Task<Schedule?> GetDraftAsync() => ReadAsync(item => item.Status == ScheduleLifecycle.Draft);

    public Task<Schedule?> GetScheduleAsync(long id) => ReadAsync(item => item.Id == id);

    private async Task<Schedule?> ReadAsync(Expression<Func<Schedule, bool>> filter)
    {
        await using var db = _database.CreateContext();
        var schedule = await db.Set<Schedule>()
            .Include(item => item.Entries)
            .SingleOrDefaultAsync(filter);

        return schedule is null ? null : new Schedule
        {
            Id = schedule.Id,
            Status = schedule.Status,
            InstallationPending = schedule.InstallationPending,
            Entries = schedule.Entries.OrderBy(entry => db.Entry(entry).Property<int>("Position").CurrentValue)
                .Select(entry => CopyOrderedEntry(db, entry)).ToList()
        };
    }

    public async Task<long> SaveDraftAsync(Schedule draft)
    {
        if (draft.Status != ScheduleLifecycle.Draft)
        {
            throw new InvalidOperationException("Сохранять можно только черновик.");
        }

        await using var db = _database.CreateContext();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var previous = await db.Set<Schedule>().SingleOrDefaultAsync(item => item.Status == ScheduleLifecycle.Draft);
        if (previous?.InstallationPending == true)
        {
            throw new InvalidOperationException("Сначала согласуйте результат установки черновика с устройством.");
        }

        long scheduleId;
        if (draft.Id == 0)
        {
            if (previous is not null)
            {
                db.Remove(previous);
                await db.SaveChangesAsync();
            }

            var replacement = new Schedule { Status = ScheduleLifecycle.Draft };
            db.Add(replacement);
            await db.SaveChangesAsync();
            scheduleId = replacement.Id;
        }
        else
        {
            if (previous?.Id != draft.Id)
            {
                throw new InvalidOperationException("Черновик изменился. Откройте редактор повторно.");
            }

            scheduleId = previous.Id;
            // Delete the old positions and cells before reusing them in this transaction.
            await db.Set<ScheduleEntry>().Where(entry => entry.ScheduleId == scheduleId).ExecuteDeleteAsync();
        }

        for (var position = 0; position < draft.Entries.Count; position++)
        {
            var source = draft.Entries[position];
            var entry = new ScheduleEntry
            {
                ScheduleId = scheduleId,
                AppointmentTime = source.AppointmentTime,
                CellId = source.CellId,
                ActualStatus = ActualIntakeStatus.Unknown,
                Doses = source.Doses.Select(dose => new MedicationDose(dose.Name, dose.TabletCount)).ToList()
            };
            // Position is part of the owned dose key. Assign it before EF tracks the dose.
            db.ChangeTracker.TrackGraph(entry, node =>
            {
                var tracked = node.Entry;
                tracked.Property("Position").CurrentValue = tracked.Entity is ScheduleEntry
                    ? position
                    : entry.Doses.FindIndex(dose => ReferenceEquals(dose, tracked.Entity));
                tracked.State = EntityState.Added;
            });
        }

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return scheduleId;
    }

    public async Task UpdateActualStatusAsync(long entryId, ActualIntakeStatus status)
    {
        if (status is not (ActualIntakeStatus.Unknown or ActualIntakeStatus.Taken or ActualIntakeStatus.NotTaken))
        {
            throw new InvalidOperationException("Этот статус нельзя указать вручную.");
        }

        await using var db = _database.CreateContext();
        var changed = await db.Set<ScheduleEntry>()
            .Where(entry => entry.Id == entryId && entry.ActualStatus != ActualIntakeStatus.Cancelled
                && db.Set<Schedule>().Any(schedule => schedule.Id == entry.ScheduleId
                    && schedule.Status != ScheduleLifecycle.Draft))
            .ExecuteUpdateAsync(setters => setters.SetProperty(entry => entry.ActualStatus, status));

        if (changed == 0)
        {
            throw new InvalidOperationException("Фактический результат доступен только для установленной и не отменённой порции.");
        }
    }

    public async Task<ScheduleEntry?> GetIntakeEntryAsync(long entryId)
    {
        await using var db = _database.CreateContext();
        var entry = await db.Set<ScheduleEntry>().SingleOrDefaultAsync(item => item.Id == entryId);
        return entry is null ? null : CopyOrderedEntry(db, entry);
    }

    private static ScheduleEntry CopyOrderedEntry(ClientDbContext db, ScheduleEntry entry) => new()
    {
        Id = entry.Id,
        ScheduleId = entry.ScheduleId,
        AppointmentTime = entry.AppointmentTime,
        CellId = entry.CellId,
        ActualStatus = entry.ActualStatus,
        Doses = entry.Doses
            .OrderBy(dose => db.Entry(dose).Property<int>("Position").CurrentValue)
            .ToList()
    };

    public async Task SetInstallationPendingAsync(long id, bool pending)
    {
        await using var db = _database.CreateContext();
        var changed = await db.Set<Schedule>()
            .Where(item => item.Id == id && item.Status == ScheduleLifecycle.Draft
                && item.InstallationPending != pending)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.InstallationPending, pending));
        if (changed != 1)
        {
            throw new InvalidOperationException("Нельзя изменить состояние отправки этого черновика.");
        }
    }

    public async Task ActivateScheduleAsync(long id, DateTime? replacedAt)
    {
        await using var db = _database.CreateContext();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var status = await db.Set<Schedule>().Where(item => item.Id == id)
            .Select(item => (ScheduleLifecycle?)item.Status).SingleOrDefaultAsync();
        if (status == ScheduleLifecycle.Active)
        {
            return;
        }

        if (status != ScheduleLifecycle.Draft)
        {
            throw new InvalidOperationException("Новое расписание отсутствует или уже закрыто.");
        }

        var oldId = await db.Set<Schedule>().Where(item => item.Status == ScheduleLifecycle.Active)
            .Select(item => (long?)item.Id).SingleOrDefaultAsync();
        if (oldId is { } active)
        {
            await CloseAsync(db, active, ScheduleLifecycle.Replaced, replacedAt);
        }

        await db.Set<Schedule>().Where(item => item.Id == id)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.Status, ScheduleLifecycle.Active)
                .SetProperty(item => item.InstallationPending, false));
        await transaction.CommitAsync();
    }

    public async Task FinishScheduleAsync(long id, DateTime? closedAt)
    {
        await using var db = _database.CreateContext();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var status = await db.Set<Schedule>().Where(item => item.Id == id)
            .Select(item => (ScheduleLifecycle?)item.Status).SingleOrDefaultAsync();
        if (status == ScheduleLifecycle.Finished)
        {
            return;
        }

        if (status != ScheduleLifecycle.Active)
        {
            throw new InvalidOperationException("Расписание не является действующим.");
        }

        await CloseAsync(db, id, ScheduleLifecycle.Finished, closedAt);
        await transaction.CommitAsync();
    }

    private static async Task CloseAsync(
        ClientDbContext db, long id, ScheduleLifecycle status, DateTime? closedAt)
    {
        await db.Set<Schedule>().Where(item => item.Id == id)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.Status, status)
                .SetProperty(item => EF.Property<DateTime?>(item, "ClosedAt"), closedAt));

        if (closedAt is not { } cutoff)
        {
            return;
        }

        await db.Set<ScheduleEntry>()
            .Where(entry => entry.ScheduleId == id && entry.AppointmentTime > cutoff
                && entry.ActualStatus == ActualIntakeStatus.Unknown
                && !db.Set<DeviceEventEntity>().Any(item => item.ScheduleId == id
                    && item.CellId == entry.CellId && item.EventType == "CELL_OPENED"
                    && item.DeviceMode == "EXECUTION" && item.OccurredAt <= cutoff))
            .ExecuteUpdateAsync(setters =>
                setters.SetProperty(entry => entry.ActualStatus, ActualIntakeStatus.Cancelled));
    }

    public async Task ConfirmLoadedAsync(long entryId)
    {
        await using var db = _database.CreateContext();
        var changed = await db.Set<ScheduleEntry>()
            .Where(entry => entry.Id == entryId && db.Set<Schedule>().Any(schedule =>
                schedule.Id == entry.ScheduleId && schedule.Status == ScheduleLifecycle.Active))
            .ExecuteUpdateAsync(setters =>
                setters.SetProperty(entry => EF.Property<bool>(entry, "LoadingConfirmed"), true));
        if (changed == 0)
        {
            throw new InvalidOperationException("Можно подтвердить только порцию действующего расписания.");
        }
    }

    public async Task<IReadOnlyList<long>> GetLoadingConfirmationsAsync(long id)
    {
        await using var db = _database.CreateContext();
        return await db.Set<ScheduleEntry>()
            .Where(entry => entry.ScheduleId == id && EF.Property<bool>(entry, "LoadingConfirmed"))
            .OrderBy(entry => EF.Property<int>(entry, "Position"))
            .Select(entry => entry.Id).ToListAsync();
    }

    public async Task<IReadOnlyList<ScheduleEntry>> ReadHistoryAsync(StatisticsFilter filter)
    {
        await using var db = _database.CreateContext();
        var query = db.Set<ScheduleEntry>().Where(entry => db.Set<Schedule>().Any(schedule =>
            schedule.Id == entry.ScheduleId && (schedule.Status == ScheduleLifecycle.Active
                || schedule.Status == ScheduleLifecycle.Finished || schedule.Status == ScheduleLifecycle.Replaced)));

        if (filter.From is { } from)
        {
            query = query.Where(entry => entry.AppointmentTime >= from);
        }

        if (filter.To is { } to)
        {
            query = query.Where(entry => entry.AppointmentTime <= to);
        }

        if (filter.ScheduleId is { } id)
        {
            query = query.Where(entry => entry.ScheduleId == id);
        }

        var entries = await query.OrderBy(entry => entry.AppointmentTime)
            .ThenBy(entry => entry.ScheduleId).ThenBy(entry => entry.Id).ToListAsync();

        var medication = filter.MedicationName?.Trim();
        return entries.Where(entry => string.IsNullOrEmpty(medication) || entry.Doses.Any(dose =>
                string.Equals(dose.Name.Trim(), medication, StringComparison.OrdinalIgnoreCase)))
            .Select(entry => CopyOrderedEntry(db, entry)).ToArray();
    }
}
