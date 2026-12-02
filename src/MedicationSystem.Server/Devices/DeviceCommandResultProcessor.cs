using MedicationSystem.Server.Data;
using MedicationSystem.Server.Domain;
using MedicationSystem.Server.Messaging;
using MedicationSystem.Server.Scheduling;
using MedicationSystem.Shared;
using Microsoft.EntityFrameworkCore;

namespace MedicationSystem.Server.Devices;

public sealed class DeviceCommandResultProcessor(
    MedicalDbContext db,
    PendingCommandRegistry pending,
    INotificationSender notifications,
    TimeProvider clock,
    ILogger<DeviceCommandResultProcessor> logger)
{
    public async Task<CommandResultAcceptance> ProcessAsync(DeviceCommandResult result, CancellationToken cancellationToken = default)
    {
        var acceptance = pending.AcceptResult(result);
        if (acceptance.Disposition != CommandResultDisposition.Accepted || acceptance.Pending is null) return acceptance;
        if (acceptance.Pending.Purpose == DeviceCommandPurpose.LoadingComplete)
        {
            if (acceptance.CompletedBatch is not null)
                await ProcessLoadingCompleteBatchAsync(acceptance.CompletedBatch, cancellationToken);
            return acceptance;
        }
        if (acceptance.Pending.Purpose is not (DeviceCommandPurpose.LoadingUnlock or DeviceCommandPurpose.IntakeUnlock or
            DeviceCommandPurpose.DirectUnlock or DeviceCommandPurpose.AutomaticLock))
            throw new InvalidOperationException($"Unsupported pending command purpose {acceptance.Pending.Purpose}.");
        return await ProcessSingleDeviceCommandAsync(acceptance.Pending, result, cancellationToken)
            ? acceptance
            : acceptance with { Disposition = CommandResultDisposition.Mismatched };
    }

    private async Task<bool> ProcessSingleDeviceCommandAsync(PendingDeviceCommand context, DeviceCommandResult result, CancellationToken cancellationToken)
    {
        var deviceCells = await db.Cells.Where(x => x.DeviceId == context.Command.DeviceId).ToListAsync(cancellationToken);
        var uniqueCells = result.Cells.Select(x => x.Id).Distinct().Count() == result.Cells.Count;
        var states = uniqueCells ? result.Cells.ToDictionary(x => x.Id, x => x) : new Dictionary<int, CellInfo>();
        var stateSnapshotValid = uniqueCells && states.Count == deviceCells.Count && deviceCells.All(x => states.ContainsKey(x.Id)) &&
                                 result.Cells.All(x => Enum.IsDefined(x.State) && !x.IsStateUnconfirmed);
        var validSnapshot = result.Success && DeviceCommandResultValidator.IsConsistent(context.Command, result) && stateSnapshotValid;
        var unknown = result.Error is "TIMEOUT" or "CALLBACK_UNCONFIRMED" || result.Success && !validSnapshot;
        DirectAccessLog? directLogToCreate = null;
        var target = deviceCells.SingleOrDefault(x => x.Id == context.Command.CellId);
        if (context.Purpose != DeviceCommandPurpose.AutomaticLock && target is null)
        {
            foreach (var cell in deviceCells) cell.IsStateUnconfirmed = true;
            await db.SaveChangesAsync(cancellationToken);
            return false;
        }

        if (validSnapshot || !result.Success && stateSnapshotValid && !unknown)
        {
            foreach (var cell in deviceCells)
            {
                cell.State = states[cell.Id].State;
                cell.IsStateUnconfirmed = false;
                if (cell.State == CellState.Blocked) cell.Mode = AccessMode.None;
            }
            if (context.Purpose != DeviceCommandPurpose.AutomaticLock && validSnapshot && target is not null)
                target.Mode = context.Purpose switch
                {
                    DeviceCommandPurpose.LoadingUnlock => AccessMode.Loading,
                    DeviceCommandPurpose.IntakeUnlock => AccessMode.Intake,
                    DeviceCommandPurpose.DirectUnlock => AccessMode.Direct,
                    _ => target.Mode
                };
        }
        else if (unknown)
        {
            foreach (var cell in deviceCells) cell.IsStateUnconfirmed = true;
        }
        else if (target is not null)
        {
            target.Mode = context.PreviousMode;
        }

        var succeeded = validSnapshot;
        if (context.Purpose == DeviceCommandPurpose.DirectUnlock && succeeded)
        {
            directLogToCreate = new DirectAccessLog
            {
                OperationId = context.OperationId,
                DoctorId = context.InitiatorId,
                PatientId = context.PatientId,
                DeviceId = context.Command.DeviceId,
                CellId = context.Command.CellId,
                UnlockedAt = result.OccurredAt == default ? clock.GetLocalNow() : result.OccurredAt
            };
        }
        if (context.Purpose == DeviceCommandPurpose.DirectUnlock && !succeeded && !unknown)
        {
            var failedLog = await db.DirectAccessLogs.SingleOrDefaultAsync(x => x.OperationId == context.OperationId, cancellationToken);
            if (failedLog is not null) db.DirectAccessLogs.Remove(failedLog);
        }

        if (context.Purpose == DeviceCommandPurpose.AutomaticLock)
        {
            var log = await db.DirectAccessLogs.SingleOrDefaultAsync(x => x.OperationId == context.OperationId, cancellationToken);
            if (log is not null)
            {
                log.ClosedAt ??= context.DoorClosedAt;
                if (succeeded) log.LockedAt = result.OccurredAt == default ? clock.GetLocalNow() : result.OccurredAt;
            }
        }

        var message = succeeded
            ? context.Purpose switch
            {
                DeviceCommandPurpose.LoadingUnlock => $"Устройство {context.Command.DeviceId}: ячейка {context.Command.CellId} разблокирована для загрузки.",
                DeviceCommandPurpose.IntakeUnlock => $"Ячейка {context.Command.CellId} разблокирована для приёма.",
                DeviceCommandPurpose.DirectUnlock => $"Внеплановая ячейка {context.Command.CellId} разблокирована.",
                _ => $"Устройство {context.Command.DeviceId} заблокировано после закрытия ячейки."
            }
            : unknown
                ? $"Не удалось подтвердить команду устройству {context.Command.DeviceId}; состояние ячеек неизвестно."
                : $"Устройство отклонило команду для ячейки {context.Command.CellId}: {result.Error ?? "ошибка команды"}.";
        var suffix = context.Purpose.ToString().ToLowerInvariant();
        var eventKey = $"device-command:{context.OperationId}:{suffix}";
        var notificationType = context.Purpose == DeviceCommandPurpose.AutomaticLock ? "INTAKE_LOCK_RESULT" : "COMMAND_RESULT";
        await notifications.EnqueueAsync(eventKey, context.InitiatorId, notificationType, message, clock.GetLocalNow(), cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        if (directLogToCreate is not null)
        {
            try
            {
                db.DirectAccessLogs.Add(directLogToCreate);
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex)
            {
                db.Entry(directLogToCreate).State = EntityState.Detached;
                logger.LogError(ex, "Could not save direct-access audit log for operation {OperationId}; the confirmed device state was preserved", context.OperationId);
                await notifications.EnqueueAsync($"direct-log-save-error:{context.OperationId}", context.InitiatorId,
                    "SAVE_ERROR", "Разблокировка устройства подтверждена, но журнал внепланового доступа сохранить не удалось. Автоматическая блокировка после закрытия дверцы остаётся активной.",
                    clock.GetLocalNow(), cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
            }
        }
        logger.LogInformation("Processed {Result} for device command {CommandId} ({Purpose})", succeeded ? "success" : unknown ? "unknown" : "rejected", result.CommandId, context.Purpose);
        return true;
    }

    private async Task ProcessLoadingCompleteBatchAsync(CommandBatchResult batch, CancellationToken cancellationToken)
    {
        var first = batch.Items[0].Pending;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var allSucceeded = true;
        var unknownDeviceIds = new HashSet<int>();
        var knownFailures = new List<string>();

        foreach (var (context, result) in batch.Items)
        {
            var deviceCells = await db.Cells.Where(x => x.DeviceId == context.Command.DeviceId).ToListAsync(cancellationToken);
            var uniqueCells = result.Cells.Select(x => x.Id).Distinct().Count() == result.Cells.Count;
            var states = uniqueCells ? result.Cells.ToDictionary(x => x.Id, x => x) : new Dictionary<int, CellInfo>();
            var completeSnapshot = uniqueCells && states.Count == deviceCells.Count && deviceCells.All(x => states.ContainsKey(x.Id));
            var validSuccess = result.Success && completeSnapshot && DeviceCommandResultValidator.IsConsistent(context.Command, result);
            var unknown = result.Error is "TIMEOUT" or "CALLBACK_UNCONFIRMED" || result.Success && !validSuccess || !completeSnapshot;
            if (validSuccess)
            {
                foreach (var cell in deviceCells)
                {
                    cell.State = states[cell.Id].State;
                    cell.Mode = CellState.Blocked == cell.State ? AccessMode.None : cell.Mode;
                    cell.IsStateUnconfirmed = false;
                }
            }
            else if (completeSnapshot && !unknown)
            {
                // A definite device rejection still carries its confirmed current physical snapshot.
                foreach (var cell in deviceCells)
                {
                    cell.State = states[cell.Id].State;
                    if (cell.State == CellState.Blocked) cell.Mode = AccessMode.None;
                    cell.IsStateUnconfirmed = false;
                }
                knownFailures.Add($"устройство {context.Command.DeviceId}: {result.Error ?? "команда отклонена"}");
            }
            else
            {
                foreach (var cell in deviceCells) cell.IsStateUnconfirmed = true;
                unknownDeviceIds.Add(context.Command.DeviceId);
            }
            allSucceeded &= validSuccess;
        }

        var taskId = first.TaskId;
        var loading = taskId is null ? null : await db.LoadingTasks.Include(x => x.RequiredCells)
            .SingleOrDefaultAsync(x => x.Id == taskId && x.PatientId == first.PatientId, cancellationToken);
        if (allSucceeded && loading is { IsCompleted: false } &&
            loading.RequiredCells.Count != 0 && loading.RequiredCells.All(x => x.IsLoaded))
        {
            var patient = await db.Users.OfType<Patient>().SingleAsync(x => x.Id == first.PatientId, cancellationToken);
            var now = clock.GetLocalNow();
            var intakes = await db.ScheduleTasks.Where(x => x.PatientId == first.PatientId && x.Date == loading.Date).ToListAsync(cancellationToken);
            loading.IsCompleted = true;
            loading.CompletedAt = now;
            ScheduleTimeAdjuster.ApplyLoadingCompletion(patient, intakes, now);
        }
        else
        {
            allSucceeded = false;
        }

        var message = allSucceeded
            ? $"Загрузка для пациента {first.PatientId} подтверждена: все устройства заблокированы."
            : unknownDeviceIds.Count > 0
                ? $"Не подтверждена блокировка устройств пациента {first.PatientId}; состояние неизвестно для: {string.Join(", ", unknownDeviceIds.Order())}."
                : $"Не удалось завершить загрузку пациента {first.PatientId}: {string.Join("; ", knownFailures)}.";
        await notifications.EnqueueAsync($"device-command:{first.OperationId}:loading-complete", first.InitiatorId,
            "LOADING_RESULT", message, clock.GetLocalNow(), cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        logger.LogInformation("Processed loading command batch {BatchId}; success={Success}", batch.BatchId, allSucceeded);
    }
}
