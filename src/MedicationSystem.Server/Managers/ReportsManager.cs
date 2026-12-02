using MedicationSystem.Server.Data;
using MedicationSystem.Server.Domain;
using MedicationSystem.Server.Devices;
using MedicationSystem.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace MedicationSystem.Server.Managers;

public sealed class ReportsManager(MedicalDbContext db)
{
    public async Task<ManagerResult<YesterdayIntakes>> GetYesterdayAsync(int patientId, CancellationToken ct = default)
    {
        var current = await db.DailyRuns.OrderByDescending(x => x.Date)
            .Select(x => (DateOnly?)x.Date).FirstOrDefaultAsync(ct);
        if (current is null || !await db.LoadingTasks.AnyAsync(x => x.PatientId == patientId && x.Date == current && x.IsCompleted, ct))
            return new(ResultCode.NotLoaded);

        var date = current.Value.AddDays(-1);
        var tasks = await db.ScheduleTasks.Where(x => x.PatientId == patientId && x.Date == date)
            .OrderBy(x => x.PlannedTime)
            .Select(x => new YesterdayTaskInfo(x.Id, x.DrugId, x.DrugName, x.Dose, x.PlannedTime,
                x.ActualTime, x.PresumedIntake, x.Confirmed)).ToListAsync(ct);
        var report = new YesterdayIntakes(date, true, tasks);
        return new(ResultCode.Success, report, tasks.Count == 0 ? "За вчера записей нет" : null);
    }

    public async Task<ManagerResult<int>> ConfirmYesterdayAsync(int patientId, YesterdayReportRequest request,
        CancellationToken ct = default)
    {
        var current = await db.DailyRuns.OrderByDescending(x => x.Date)
            .Select(x => (DateOnly?)x.Date).FirstOrDefaultAsync(ct);
        if (current is null || request.Date != current.Value.AddDays(-1) ||
            !await db.LoadingTasks.AnyAsync(x => x.PatientId == patientId && x.Date == current && x.IsCompleted, ct))
            return new(ResultCode.Conflict, Message: "INCORRECT_DATA");

        var tasks = await db.ScheduleTasks.Where(x => x.PatientId == patientId && x.Date == request.Date).ToListAsync(ct);
        var confirmations = request.Confirmations;
        if (confirmations.Select(x => x.TaskId).Distinct().Count() != tasks.Count || confirmations.Count != tasks.Count ||
            !tasks.Select(x => x.Id).Order().SequenceEqual(confirmations.Select(x => x.TaskId).Order()))
            return new(ResultCode.IncorrectData, Message: "INCOMPLETE_REPORT");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        foreach (var task in tasks)
        {
            task.Confirmed = confirmations.Single(x => x.TaskId == task.Id).Taken;
            db.ScheduleArchive.Add(new ScheduleArchiveUnit
            {
                PatientId = patientId,
                Date = task.Date,
                DrugId = task.DrugId,
                DrugName = task.DrugName,
                PresumedIntake = task.PresumedIntake,
                Confirmed = task.Confirmed,
                IsReviewed = true,
                ActualTime = task.ActualTime
            });
        }
        db.ScheduleTasks.RemoveRange(tasks);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(ResultCode.Success, tasks.Count);
    }

    public Task<List<ArchiveInfo>> GetStatisticsAsync(int patientId, CancellationToken ct = default) =>
        db.ScheduleArchive.Where(x => x.PatientId == patientId).OrderByDescending(x => x.Date)
            .Select(x => new ArchiveInfo(x.Date, x.DrugId, x.DrugName, x.PresumedIntake,
                x.Confirmed, x.IsReviewed, x.ActualTime)).ToListAsync(ct);
}

public sealed class NotificationsManager(MedicalDbContext db, TimeProvider clock)
{
    public Task<List<NotificationData>> GetPendingAsync(int recipientId, CancellationToken ct = default) =>
        db.Notifications.Where(x => x.RecipientUserId == recipientId && x.AcknowledgedAt == null)
            .OrderBy(x => x.CreatedAt)
            .Select(x => new NotificationData(x.EventId, x.Type, x.Message, x.CreatedAt)).ToListAsync(ct);

    public async Task<int> AcknowledgeAsync(int recipientId, Guid[] eventIds, CancellationToken ct = default)
    {
        var rows = await db.Notifications.Where(x => eventIds.Contains(x.EventId) &&
            x.RecipientUserId == recipientId && x.AcknowledgedAt == null).ToListAsync(ct);
        foreach (var row in rows) row.AcknowledgedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return rows.Count;
    }
}

public sealed class DailyTasksManager(MedicalDbContext db, TimeProvider clock)
{
    public async Task<ManagerResult<LoadingInfo>> GetLoadingAsync(int patientId, CancellationToken ct = default)
    {
        var date = await db.DailyRuns.OrderByDescending(x => x.Date)
            .Select(x => (DateOnly?)x.Date).FirstOrDefaultAsync(ct);
        if (date is null) return new(ResultCode.NotFound);
        var task = await db.LoadingTasks.Include(x => x.RequiredCells)
            .SingleOrDefaultAsync(x => x.PatientId == patientId && x.Date == date, ct);
        if (task is null) return new(ResultCode.NotFound);
        var intakes = await db.ScheduleTasks.Where(x => x.PatientId == patientId && x.Date == date)
            .OrderBy(x => x.PlannedTime)
            .Select(x => new ScheduleTaskInfo(x.Id, x.DrugId, x.DrugName, x.Dose, x.DeviceId,
                x.CellId, x.PlannedTime, x.IsCompleted)).ToListAsync(ct);
        return new(ResultCode.Success, new LoadingInfo(task.Id, patientId, task.Date, task.PlannedTime,
            task.RequiredCells.Count, task.RequiredCells.Count(x => x.IsLoaded), task.IsCompleted, intakes));
    }

    public async Task<IReadOnlyList<ScheduleTaskInfo>> GetAvailableIntakesAsync(int patientId, CancellationToken ct = default)
    {
        var date = await db.DailyRuns.OrderByDescending(x => x.Date)
            .Select(x => (DateOnly?)x.Date).FirstOrDefaultAsync(ct);
        if (date is null || !await db.LoadingTasks.AnyAsync(x => x.PatientId == patientId && x.Date == date && x.IsCompleted, ct))
            return [];
        var now = clock.GetLocalNow();
        return await db.ScheduleTasks.Where(x => x.PatientId == patientId && x.Date == date && !x.IsCompleted && x.PlannedTime <= now)
            .OrderBy(x => x.PlannedTime)
            .Select(x => new ScheduleTaskInfo(x.Id, x.DrugId, x.DrugName, x.Dose, x.DeviceId,
                x.CellId, x.PlannedTime, x.IsCompleted)).ToListAsync(ct);
    }
}

public sealed class LoadingOperationsManager(MedicalDbContext db, TimeProvider clock,
    OperationCoordinator operations, DeviceCommandSubmissionQueue commandQueue, IConfiguration configuration)
{
    public async Task<ManagerResult<CommandAccepted>> RequestUnlockAsync(int patientId, int initiatorId,
        UnlockRequest request, CancellationToken ct = default)
    {
        var date = await db.DailyRuns.OrderByDescending(x => x.Date)
            .Select(x => (DateOnly?)x.Date).FirstOrDefaultAsync(ct);
        var task = date is null ? null : await db.LoadingTasks.Include(x => x.RequiredCells)
            .SingleOrDefaultAsync(x => x.PatientId == patientId && x.Date == date, ct);
        var requiredCell = task?.RequiredCells.SingleOrDefault(x => x.DeviceId == request.DeviceId && x.CellId == request.CellId);
        if (task is null || task.IsCompleted || requiredCell is null)
            return new(ResultCode.IncorrectData, Message: "Ячейка не входит в сегодняшнюю загрузку");
        if (task.PlannedTime > clock.GetLocalNow()) return new(ResultCode.TooEarly);

        var cell = await db.Cells.SingleOrDefaultAsync(c => c.Id == request.CellId && c.DeviceId == request.DeviceId, ct);
        if (cell is null) return new(ResultCode.NotFound);
        var anyBusy = await db.Cells.AnyAsync(c => c.Device!.PatientId == patientId &&
            (c.State == CellState.Opened || c.IsStateUnconfirmed), ct);
        if (cell.State == CellState.Opened || cell.IsStateUnconfirmed || anyBusy) return new(ResultCode.CellBusy);

        var continuation = cell.Mode == AccessMode.Loading || await db.Cells.AnyAsync(c =>
            c.Device!.PatientId == patientId && c.Mode == AccessMode.Loading, ct);
        if (!operations.TryEnterPatient(patientId, continuation))
            return new(operations.IsTransitioning ? ResultCode.DayTransitionPending : ResultCode.CellBusy);

        try
        {
            var previousMode = cell.Mode;
            cell.Mode = AccessMode.Loading;
            await db.SaveChangesAsync(ct);
            var operationId = Guid.NewGuid();
            var command = new DeviceCommand(Guid.NewGuid(), request.DeviceId, request.CellId,
                DeviceCommandType.Unlock, AllowSwitch: true, OperationId: operationId);
            var timeoutSeconds = Math.Clamp(configuration.GetValue("DeviceCommandTimeoutSeconds", 10), 1, 120);
            var pending = new PendingDeviceCommand(command, operationId, DeviceCommandPurpose.LoadingUnlock,
                patientId, initiatorId, DateTimeOffset.UtcNow.AddSeconds(timeoutSeconds), PreviousMode: previousMode);
            if (!commandQueue.TryEnqueue(pending))
            {
                cell.Mode = previousMode;
                await db.SaveChangesAsync(ct);
                return new(ResultCode.Conflict, Message: "SERVICE_UNAVAILABLE");
            }
            return new(ResultCode.Success, new CommandAccepted(command.CommandId, "ACCEPTED"));
        }
        finally { operations.ExitPatient(patientId); }
    }

    public async Task<ManagerResult<LoadingCompleteAccepted>> CompleteAsync(int patientId, int initiatorId,
        CancellationToken ct = default)
    {
        if (!operations.TryEnterPatient(patientId, continuation: true))
            return new(ResultCode.CellBusy, ErrorCode: "CELL_BUSY");
        try
        {
            var date = await db.DailyRuns.OrderByDescending(x => x.Date)
                .Select(x => (DateOnly?)x.Date).FirstOrDefaultAsync(ct);
            var task = date is null ? null : await db.LoadingTasks.Include(x => x.RequiredCells)
                .SingleOrDefaultAsync(x => x.PatientId == patientId && x.Date == date, ct);
            if (task is null) return new(ResultCode.NotFound);
            if (task.IsCompleted) return new(ResultCode.Success, Message: "ALREADY_COMPLETED");
            if (task.RequiredCells.Count == 0 || task.RequiredCells.Any(x => !x.IsLoaded))
                return new(ResultCode.Conflict, ErrorCode: "CELLS_NOT_LOADED");

            var devices = await db.Devices.Where(d => d.PatientId == patientId)
                .Select(d => d.Id).Order().ToArrayAsync(ct);
            if (devices.Length == 0) return new(ResultCode.Conflict, ErrorCode: "NO_ASSIGNED_DEVICES");
            var cells = await db.Cells.Where(x => devices.Contains(x.DeviceId)).ToListAsync(ct);
            if (cells.Any(x => x.State == CellState.Opened)) return new(ResultCode.Conflict, ErrorCode: "DOOR_OPEN");
            if (cells.Any(x => x.IsStateUnconfirmed)) return new(ResultCode.Conflict, ErrorCode: "STATE_UNCONFIRMED");

            var batchId = Guid.NewGuid();
            var timeoutSeconds = Math.Clamp(configuration.GetValue("DeviceCommandTimeoutSeconds", 10), 1, 120);
            var deadline = DateTimeOffset.UtcNow.AddSeconds(timeoutSeconds);
            var commands = devices.Select(deviceId =>
            {
                var command = new DeviceCommand(Guid.NewGuid(), deviceId, 0, DeviceCommandType.LockAll, OperationId: batchId);
                return new PendingDeviceCommand(command, batchId, DeviceCommandPurpose.LoadingComplete,
                    patientId, initiatorId, deadline, TaskId: task.Id, BatchId: batchId);
            }).ToArray();
            if (!commandQueue.TryEnqueueBatch(batchId, commands))
                return new(ResultCode.Conflict, ErrorCode: "SERVICE_UNAVAILABLE");
            return new(ResultCode.Success, new LoadingCompleteAccepted(batchId,
                commands.Select(x => x.Command.CommandId).ToArray()));
        }
        finally { operations.ExitPatient(patientId); }
    }
}

public sealed record LoadingCompleteAccepted(Guid OperationId, IReadOnlyList<Guid> CommandIds);
