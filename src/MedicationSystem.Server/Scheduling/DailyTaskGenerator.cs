using MedicationSystem.Server.Data;
using MedicationSystem.Server.Domain;
using MedicationSystem.Server.Devices;
using MedicationSystem.Server.Messaging;
using Microsoft.EntityFrameworkCore;

namespace MedicationSystem.Server.Scheduling;

public sealed class DailyTaskGenerator(IServiceScopeFactory scopes, TimeProvider timeProvider, OperationCoordinator operations, ILogger<DailyTaskGenerator> logger, IConfiguration? configuration = null, PendingCommandRegistry? pending = null)
    : BackgroundService
{
    private readonly int _tickMilliseconds = Math.Clamp(configuration?.GetValue("Scheduling:TickMilliseconds", 3000) ?? 3000, 250, 60_000);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(_tickMilliseconds));
        do
        {
            try { await GenerateForToday(stoppingToken); await CheckRemindersForToday(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Daily task generation failed"); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task CheckRemindersForToday(CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();
        var notifications = scope.ServiceProvider.GetRequiredService<INotificationSender>();
        var now = timeProvider.GetLocalNow();
        var date = DateOnly.FromDateTime(now.DateTime);
        var loadings = await db.LoadingTasks.Where(x => x.Date == date && !x.IsCompleted && x.PlannedTime <= now).ToListAsync(ct);
        foreach (var task in loadings)
        {
            var patient = await db.Users.OfType<Patient>().SingleAsync(x => x.Id == task.PatientId, ct);
            if (!task.ReminderSent && patient.NurseId is null)
                task.ReminderSent = true;
            if (!task.ReminderSent && patient.NurseId is not null)
            {
                var eventId = await notifications.EnqueueAsync($"loading-reminder:{task.Id}", patient.NurseId.Value, "LOADING_REMINDER",
                    $"Время загрузить лекарства пациенту {DisplayName(patient)}", now, ct);
                task.ReminderSent = await notifications.IsAcknowledgedAsync(eventId, ct);
            }
            var firstIntake = await db.ScheduleTasks.Where(x => x.PatientId == task.PatientId && x.Date == date).OrderBy(x => x.PlannedTime).Select(x => (DateTimeOffset?)x.PlannedTime).FirstOrDefaultAsync(ct);
            if (!task.OverdueNotified && firstIntake is not null && firstIntake <= now)
            {
                var eventId = await notifications.EnqueueAsync($"loading-overdue:{task.Id}", patient.DoctorId, "LOADING_OVERDUE",
                    $"Загрузка лекарств пациенту {DisplayName(patient)} не завершена к первому приёму", now, ct);
                task.OverdueNotified = await notifications.IsAcknowledgedAsync(eventId, ct);
            }
        }
        var finishedLoadings = await db.LoadingTasks.Where(x => x.Date == date && x.IsCompleted).Select(x => x.PatientId).ToListAsync(ct);
        foreach (var patientId in finishedLoadings)
        {
            var patient = await db.Users.OfType<Patient>().SingleAsync(x => x.Id == patientId, ct);
            var due = await db.ScheduleTasks.Where(x => x.PatientId == patientId && x.Date == date && !x.IsCompleted && !x.ReminderSent && x.PlannedTime <= now).ToListAsync(ct);
            foreach (var task in due)
            {
                var eventIds = new List<Guid>
                {
                    await notifications.EnqueueAsync($"intake-reminder:{task.Id}", patient.Id, "INTAKE_REMINDER", $"Время приёма: {task.DrugName}", now, ct)
                };
                if (patient.NurseId is not null)
                    eventIds.Add(await notifications.EnqueueAsync($"intake-reminder:{task.Id}", patient.NurseId.Value, "INTAKE_REMINDER",
                        $"Пациенту {DisplayName(patient)} пора принять: {task.DrugName}", now, ct));
                var acknowledged = true;
                foreach (var eventId in eventIds) acknowledged &= await notifications.IsAcknowledgedAsync(eventId, ct);
                task.ReminderSent = acknowledged;
            }
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task GenerateForToday(CancellationToken cancellationToken = default)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();
        var today = DateOnly.FromDateTime(timeProvider.GetLocalNow().DateTime);
        var lastRun = await db.DailyRuns.OrderByDescending(x => x.Date).Select(x => (DateOnly?)x.Date).FirstOrDefaultAsync(cancellationToken);
        if (lastRun is not null && today <= lastRun.Value) return;
        operations.BeginDayTransition();
        try
        {
        if (operations.HasActiveRequests || pending?.HasPending == true || await db.Cells.AnyAsync(x => x.State != MedicationSystem.Shared.CellState.Blocked || x.Mode != MedicationSystem.Shared.AccessMode.None || x.IsStateUnconfirmed, cancellationToken)) return;
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        // A concurrent timer instance or process can win the unique daily-run key.
        var currentRun = await db.DailyRuns.OrderByDescending(x => x.Date).Select(x => (DateOnly?)x.Date).FirstOrDefaultAsync(cancellationToken);
        if (currentRun is not null && today <= currentRun.Value) { operations.FinishDayTransition(); return; }
        var cutoff = today.AddDays(-1);
        var oldTasks = await db.ScheduleTasks.Where(t => t.Date < cutoff).ToListAsync(cancellationToken);
        db.ScheduleArchive.AddRange(oldTasks.Select(t => new ScheduleArchiveUnit { PatientId = t.PatientId, Date = t.Date, DrugId = t.DrugId, DrugName = t.DrugName, PresumedIntake = t.PresumedIntake, Confirmed = t.Confirmed, IsReviewed = false, ActualTime = t.ActualTime }));
        db.ScheduleTasks.RemoveRange(oldTasks);
        var oldLoading = await db.LoadingTasks.Where(t => t.Date < cutoff).ToListAsync(cancellationToken);
        db.LoadingTasks.RemoveRange(oldLoading);
        var patients = await db.Users.OfType<Patient>().ToListAsync(cancellationToken);
        foreach (var patient in patients) patient.Offset = TimeSpan.Zero;
        var schedules = await db.Schedules.Include(s => s.Units).ThenInclude(u => u.Drug).ToListAsync(cancellationToken);
        foreach (var schedule in schedules)
        {
            var loadingAt = AtLocalDate(today, schedule.LoadingTime);
            var load = new ScheduleLoadingTask { PatientId = schedule.PatientId, Date = today, PlannedTime = loadingAt };
            load.RequiredCells = schedule.Units.Select(u => new LoadingTaskCell { DeviceId = u.DeviceId, CellId = u.CellId }).DistinctBy(c => (c.DeviceId, c.CellId)).ToList();
            db.LoadingTasks.Add(load);
            foreach (var unit in schedule.Units)
            {
                db.ScheduleTasks.Add(new ScheduleTask { PatientId = schedule.PatientId, Date = today, PlannedTime = AtLocalDate(today, unit.PlannedTime), DrugId = unit.DrugId, DrugName = unit.Drug?.Name ?? "Неизвестное лекарство", Dose = unit.Dose, DeviceId = unit.DeviceId, CellId = unit.CellId });
            }
        }
        db.DailyRuns.Add(new DailyRun { Date = today });
        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        operations.FinishDayTransition();
        }
        catch
        {
            operations.FinishDayTransition();
            throw;
        }
    }

    private DateTimeOffset AtLocalDate(DateOnly date, TimeOnly time)
    {
        var local = DateTime.SpecifyKind(date.ToDateTime(time), DateTimeKind.Unspecified);
        return new DateTimeOffset(local, timeProvider.LocalTimeZone.GetUtcOffset(local));
    }

    private static string DisplayName(Patient patient) => string.Join(" ",
        new[] { patient.FirstName, patient.LastName, patient.Patronymic }.Where(x => !string.IsNullOrWhiteSpace(x)));
}
