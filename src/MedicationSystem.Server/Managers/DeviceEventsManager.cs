using MedicationSystem.Server.Data;
using MedicationSystem.Server.Devices;
using MedicationSystem.Server.Domain;
using MedicationSystem.Server.Messaging;
using MedicationSystem.Server.Scheduling;
using MedicationSystem.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace MedicationSystem.Server.Managers;

public enum DeviceEventOutcomeKind { Success, Duplicate, InvalidEvent, NotFound, TransitionPending, EventConflict, InvalidTransition }
public sealed record DeviceEventOutcome(DeviceEventOutcomeKind Kind, CellState? State = null, CellState? PreviousState = null);

public sealed class DeviceEventsManager(MedicalDbContext db,
    OperationCoordinator operations, DeviceEventDeduplicator eventDeduplicator,
    INotificationSender notifications, DeviceCommandSubmissionQueue commandQueue,
    IConfiguration configuration)
{
    public async Task<DeviceEventOutcome> ProcessStateChangedAsync(int deviceId, int cellId,
        CellStateChangedEvent stateEvent, CancellationToken ct = default)
    {
        if (stateEvent.EventId == Guid.Empty || stateEvent.DeviceId != deviceId || stateEvent.CellId != cellId)
            return new(DeviceEventOutcomeKind.InvalidEvent);
        var state = stateEvent.State;
        var cell = await db.Cells.SingleOrDefaultAsync(c => c.Id == cellId && c.DeviceId == deviceId, ct);
        if (cell is null) return new(DeviceEventOutcomeKind.NotFound);
        if (!operations.TryEnter(continuation: cell.Mode != AccessMode.None || state == CellState.Blocked))
            return new(DeviceEventOutcomeKind.TransitionPending);

        var disposition = eventDeduplicator.TryAccept(stateEvent);
        if (disposition == EventDisposition.Duplicate)
        {
            operations.Exit();
            return new(DeviceEventOutcomeKind.Duplicate, state);
        }
        if (disposition is EventDisposition.Invalid or EventDisposition.Conflict)
        {
            operations.Exit();
            return new(disposition == EventDisposition.Conflict ? DeviceEventOutcomeKind.EventConflict : DeviceEventOutcomeKind.InvalidEvent);
        }

        try
        {
            var previous = cell.State;
            var wasUnconfirmed = cell.IsStateUnconfirmed;
            if (!Enum.IsDefined(state) || (previous != state && !wasUnconfirmed && !IsAllowedTransition(previous, state)) ||
                (state != CellState.Blocked && cell.Mode == AccessMode.None))
            {
                eventDeduplicator.Forget(stateEvent.EventId);
                return new(DeviceEventOutcomeKind.InvalidTransition, state, previous);
            }
            cell.State = state;
            cell.IsStateUnconfirmed = false;
            var now = stateEvent.OccurredAt;
            if (state == CellState.Blocked && wasUnconfirmed)
            {
                cell.Mode = AccessMode.None;
                var failedDirect = await db.DirectAccessLogs.Where(x => x.DeviceId == deviceId && x.CellId == cellId &&
                        x.LockedAt == null && x.OpenedAt == null).OrderByDescending(x => x.UnlockedAt).FirstOrDefaultAsync(ct);
                if (failedDirect is not null) db.DirectAccessLogs.Remove(failedDirect);
            }

            var date = await db.DailyRuns.OrderByDescending(x => x.Date).Select(x => (DateOnly?)x.Date).FirstOrDefaultAsync(ct);
            if (previous != state && state == CellState.Opened && date is not null && cell.Mode == AccessMode.Loading)
            {
                var loading = await db.LoadingTasks.Include(x => x.RequiredCells).SingleOrDefaultAsync(x =>
                    x.Date == date && x.RequiredCells.Any(r => r.DeviceId == deviceId && r.CellId == cellId), ct);
                var loaded = loading?.RequiredCells.SingleOrDefault(r => r.DeviceId == deviceId && r.CellId == cellId);
                if (loaded is not null) loaded.IsLoaded = true;
            }
            if (previous != state && state == CellState.Opened && date is not null && cell.Mode == AccessMode.Intake)
                await RecordPresumedIntakeAsync(deviceId, cellId, date.Value, now, ct);
            if (previous != state && state == CellState.Opened && cell.Mode == AccessMode.Direct)
            {
                var log = await db.DirectAccessLogs.Where(x => x.DeviceId == deviceId && x.CellId == cellId && x.LockedAt == null)
                    .OrderByDescending(x => x.UnlockedAt).FirstOrDefaultAsync(ct);
                if (log is not null) log.OpenedAt ??= now;
            }

            var shouldLock = previous == CellState.Opened && state == CellState.Unlocked &&
                cell.Mode is AccessMode.Intake or AccessMode.Direct;
            await db.SaveChangesAsync(ct);
            if (shouldLock) await QueueAutomaticLockAsync(deviceId, stateEvent, now, ct);
            return new(DeviceEventOutcomeKind.Success, state);
        }
        catch
        {
            eventDeduplicator.Forget(stateEvent.EventId);
            throw;
        }
        finally { operations.Exit(); }
    }

    private async Task RecordPresumedIntakeAsync(int deviceId, int cellId, DateOnly date, DateTimeOffset now,
        CancellationToken ct)
    {
        var intake = await db.ScheduleTasks.SingleOrDefaultAsync(x => x.Date == date && x.DeviceId == deviceId &&
            x.CellId == cellId && !x.IsCompleted, ct);
        if (intake is null) return;
        var sameDayTasks = await db.ScheduleTasks.Where(x => x.PatientId == intake.PatientId && x.Date == intake.Date).ToListAsync(ct);
        var patient = await db.Patients.SingleAsync(x => x.Id == intake.PatientId, ct);
        ScheduleTimeAdjuster.ApplyPresumedIntake(patient, intake, sameDayTasks, now);
        var recipients = new[] { patient.Id, patient.DoctorId, patient.NurseId }.Where(x => x.HasValue).Select(x => x!.Value).Distinct();
        foreach (var recipientId in recipients)
            await notifications.EnqueueAsync($"presumed-intake:{intake.Id}", recipientId, "PRESUMED_INTAKE",
                $"Зафиксировано открытие ячейки для приёма {intake.DrugName}; фактический приём не подтверждён", now);
    }

    private async Task QueueAutomaticLockAsync(int deviceId, CellStateChangedEvent stateEvent, DateTimeOffset now,
        CancellationToken ct)
    {
        var log = await db.DirectAccessLogs.Where(x => x.DeviceId == deviceId && x.CellId == stateEvent.CellId && x.LockedAt == null)
            .OrderByDescending(x => x.UnlockedAt).FirstOrDefaultAsync(ct);
        if (log is not null) log.ClosedAt ??= now;
        var patientId = await db.Devices.Where(x => x.Id == deviceId).Select(x => x.PatientId).SingleOrDefaultAsync(ct);
        if (patientId is not null)
        {
            var operationId = log?.OperationId ?? stateEvent.EventId;
            var initiatorId = log?.DoctorId ?? patientId.Value;
            var command = new DeviceCommand(Guid.NewGuid(), deviceId, 0, DeviceCommandType.LockAll, OperationId: operationId);
            var timeoutSeconds = Math.Clamp(configuration.GetValue("DeviceCommandTimeoutSeconds", 10), 1, 120);
            var pending = new PendingDeviceCommand(command, operationId, DeviceCommandPurpose.AutomaticLock,
                patientId.Value, initiatorId, DateTimeOffset.UtcNow.AddSeconds(timeoutSeconds), DoorClosedAt: now);
            if (!commandQueue.TryEnqueue(pending))
                await notifications.EnqueueAsync($"device-command:{operationId}:automatic-lock", initiatorId,
                    "INTAKE_LOCK_RESULT", $"Дверца закрыта, но команда блокировки устройства {deviceId} не поставлена в очередь.", now);
        }
        await db.SaveChangesAsync(ct);
    }

    private static bool IsAllowedTransition(CellState previous, CellState next) => (previous, next) switch
    {
        (CellState.Blocked, CellState.Unlocked) => true,
        (CellState.Unlocked, CellState.Opened) => true,
        (CellState.Opened, CellState.Unlocked) => true,
        (CellState.Unlocked, CellState.Blocked) => true,
        _ => false
    };
}
