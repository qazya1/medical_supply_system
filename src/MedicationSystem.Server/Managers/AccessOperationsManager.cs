using MedicationSystem.Server.Data;
using MedicationSystem.Server.Devices;
using MedicationSystem.Server.Domain;
using MedicationSystem.Server.Messaging;
using MedicationSystem.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace MedicationSystem.Server.Managers;

public sealed class AccessOperationsManager(MedicalDbContext db, TimeProvider clock,
    OperationCoordinator operations, INotificationSender notifications,
    DeviceCommandSubmissionQueue commandQueue, IConfiguration configuration)
{
    public async Task<ManagerResult<CommandAccepted>> RequestIntakeUnlockAsync(int patientId, int taskId,
        UnlockRequest request, CancellationToken ct = default)
    {
        var task = await db.ScheduleTasks.SingleOrDefaultAsync(x => x.Id == taskId && x.PatientId == patientId, ct);
        if (task is null) return new(ResultCode.NotFound);
        if (task.IsCompleted || task.DeviceId != request.DeviceId || task.CellId != request.CellId)
            return new(ResultCode.IncorrectData, Message: "INCORRECT_DATA");
        if (task.PlannedTime > clock.GetLocalNow()) return new(ResultCode.TooEarly, Message: "TOO_EARLY");

        if (!await db.LoadingTasks.AnyAsync(x => x.PatientId == patientId && x.Date == task.Date && x.IsCompleted, ct))
        {
            var patient = await db.Patients.Where(x => x.Id == patientId)
                .Select(x => new { x.NurseId, x.FirstName, x.LastName, x.Patronymic }).SingleAsync(ct);
            if (patient.NurseId is not null)
            {
                var name = string.Join(" ", new[] { patient.FirstName, patient.LastName, patient.Patronymic }
                    .Where(x => !string.IsNullOrWhiteSpace(x)));
                await notifications.EnqueueAsync($"loading-required:{task.Id}", patient.NurseId.Value,
                    "LOADING_REQUIRED", $"Пациент {name} запросил лекарство до завершения загрузки", clock.GetLocalNow());
                await db.SaveChangesAsync(ct);
            }
            return new(ResultCode.NotLoaded, Message: "NOT_LOADED");
        }

        if (await db.Cells.AnyAsync(c => c.Device!.PatientId == patientId &&
            (c.State == CellState.Opened || c.State == CellState.Unlocked || c.IsStateUnconfirmed), ct))
            return new(ResultCode.CellBusy, Message: "CELL_BUSY");
        var cell = await db.Cells.SingleOrDefaultAsync(c => c.Id == request.CellId && c.DeviceId == request.DeviceId &&
            c.Device!.PatientId == patientId, ct);
        if (cell is null || cell.State != CellState.Blocked)
            return new(ResultCode.IncorrectData, Message: "INCORRECT_DATA");
        if (!operations.TryEnterPatient(patientId, continuation: cell.Mode == AccessMode.Intake))
            return new(operations.IsTransitioning ? ResultCode.DayTransitionPending : ResultCode.CellBusy,
                Message: operations.IsTransitioning ? "DAY_TRANSITION_PENDING" : "CELL_BUSY");

        try
        {
            var previousMode = cell.Mode;
            cell.Mode = AccessMode.Intake;
            await db.SaveChangesAsync(ct);
            var operationId = Guid.NewGuid();
            var command = new DeviceCommand(Guid.NewGuid(), request.DeviceId, request.CellId,
                DeviceCommandType.Unlock, OperationId: operationId);
            var timeoutSeconds = Math.Clamp(configuration.GetValue("DeviceCommandTimeoutSeconds", 10), 1, 120);
            var pending = new PendingDeviceCommand(command, operationId, DeviceCommandPurpose.IntakeUnlock,
                patientId, patientId, DateTimeOffset.UtcNow.AddSeconds(timeoutSeconds), TaskId: taskId,
                PreviousMode: previousMode);
            if (!commandQueue.TryEnqueue(pending))
            {
                cell.Mode = previousMode;
                await db.SaveChangesAsync(ct);
                return new(ResultCode.Conflict, Message: "SERVICE_UNAVAILABLE");
            }
            return new(ResultCode.Success, new CommandAccepted(command.CommandId, "ACCEPTED", operationId));
        }
        finally { operations.ExitPatient(patientId); }
    }

    public async Task<ManagerResult<CommandAccepted>> RequestDirectUnlockAsync(int patientId, int doctorId,
        UnlockRequest request, CancellationToken ct = default)
    {
        var cell = await db.Cells.SingleOrDefaultAsync(c => c.Id == request.CellId && c.DeviceId == request.DeviceId &&
            c.Device!.PatientId == patientId, ct);
        if (cell is null) return new(ResultCode.NotFound);
        if (cell.State != CellState.Blocked || cell.IsStateUnconfirmed || cell.Mode != AccessMode.None ||
            await db.Cells.AnyAsync(c => c.Device!.PatientId == patientId &&
                (c.State != CellState.Blocked || c.IsStateUnconfirmed), ct))
            return new(ResultCode.CellBusy, Message: "CELL_BUSY");
        if (!operations.TryEnterPatient(patientId))
            return new(operations.IsTransitioning ? ResultCode.DayTransitionPending : ResultCode.CellBusy,
                Message: operations.IsTransitioning ? "DAY_TRANSITION_PENDING" : "CELL_BUSY");

        try
        {
            var previousMode = cell.Mode;
            cell.Mode = AccessMode.Direct;
            var operationId = Guid.NewGuid();
            await db.SaveChangesAsync(ct);
            var command = new DeviceCommand(Guid.NewGuid(), request.DeviceId, request.CellId,
                DeviceCommandType.Unlock, OperationId: operationId);
            var timeoutSeconds = Math.Clamp(configuration.GetValue("DeviceCommandTimeoutSeconds", 10), 1, 120);
            var pending = new PendingDeviceCommand(command, operationId, DeviceCommandPurpose.DirectUnlock,
                patientId, doctorId, DateTimeOffset.UtcNow.AddSeconds(timeoutSeconds), PreviousMode: previousMode);
            if (!commandQueue.TryEnqueue(pending))
            {
                cell.Mode = previousMode;
                await db.SaveChangesAsync(ct);
                return new(ResultCode.Conflict, Message: "SERVICE_UNAVAILABLE");
            }
            return new(ResultCode.Success, new CommandAccepted(command.CommandId, "ACCEPTED", operationId));
        }
        finally { operations.ExitPatient(patientId); }
    }
}
