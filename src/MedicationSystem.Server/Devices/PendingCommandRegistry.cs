using MedicationSystem.Shared;

namespace MedicationSystem.Server.Devices;

public enum DeviceCommandPurpose { LoadingUnlock, LoadingComplete, IntakeUnlock, DirectUnlock, AutomaticLock }

public sealed record PendingDeviceCommand(
    DeviceCommand Command,
    Guid OperationId,
    DeviceCommandPurpose Purpose,
    int PatientId,
    int InitiatorId,
    DateTimeOffset Deadline,
    int? TaskId = null,
    AccessMode PreviousMode = AccessMode.None,
    DateTimeOffset? DoorClosedAt = null,
    Guid? BatchId = null);

public sealed record CommandBatchResult(Guid BatchId, IReadOnlyList<(PendingDeviceCommand Pending, DeviceCommandResult Result)> Items);

public enum CommandResultDisposition { Accepted, Duplicate, Unknown, Mismatched }

public sealed record CommandResultAcceptance(
    CommandResultDisposition Disposition,
    PendingDeviceCommand? Pending = null,
    CommandBatchResult? CompletedBatch = null);

/// <summary>In-memory registry for live device commands; pending state is process-local by design.</summary>
public sealed class PendingCommandRegistry
{
    private readonly object _sync = new();
    private readonly Dictionary<Guid, PendingDeviceCommand> _pending = [];
    private readonly HashSet<Guid> _completed = [];
    private readonly HashSet<Guid> _timeoutReported = [];
    private readonly Dictionary<Guid, BatchState> _batches = [];

    public void Register(PendingDeviceCommand command)
    {
        lock (_sync)
        {
            if (command.BatchId is { } batchId && !_batches.ContainsKey(batchId))
                throw new InvalidOperationException($"Batch {batchId} was not registered.");
            if (!_pending.TryAdd(command.Command.CommandId, command))
                throw new InvalidOperationException($"Command {command.Command.CommandId} is already pending.");
        }
    }

    public void RegisterBatch(Guid batchId, int expectedCommands)
    {
        if (batchId == Guid.Empty || expectedCommands < 1) throw new ArgumentOutOfRangeException(nameof(expectedCommands));
        lock (_sync)
        {
            if (!_batches.TryAdd(batchId, new BatchState(expectedCommands)))
                throw new InvalidOperationException($"Batch {batchId} is already registered.");
        }
    }

    public CommandResultAcceptance AcceptResult(DeviceCommandResult result)
    {
        lock (_sync)
        {
            if (_completed.Contains(result.CommandId)) return new(CommandResultDisposition.Duplicate);
            if (!_pending.TryGetValue(result.CommandId, out var pending)) return new(CommandResultDisposition.Unknown);
            if (result.DeviceId != pending.Command.DeviceId || result.CellId != pending.Command.CellId)
                return new(CommandResultDisposition.Mismatched, pending);

            _pending.Remove(result.CommandId);
            _timeoutReported.Remove(result.CommandId);
            _completed.Add(result.CommandId);
            if (pending.BatchId is not { } batchId) return new(CommandResultDisposition.Accepted, pending);

            var batch = _batches[batchId];
            batch.Items.Add((pending, result));
            if (batch.Items.Count < batch.ExpectedCommands) return new(CommandResultDisposition.Accepted, pending);
            _batches.Remove(batchId);
            return new(CommandResultDisposition.Accepted, pending,
                new CommandBatchResult(batchId, batch.Items.ToArray()));
        }
    }

    public IReadOnlyList<PendingDeviceCommand> TakeExpired(DateTimeOffset now)
    {
        lock (_sync)
        {
            var expired = _pending.Values.Where(x => x.Deadline <= now && !_timeoutReported.Contains(x.Command.CommandId)).ToArray();
            foreach (var command in expired)
                _timeoutReported.Add(command.Command.CommandId);
            return expired;
        }
    }

    public bool IsPending(Guid commandId)
    {
        lock (_sync) return _pending.ContainsKey(commandId);
    }

    public bool HasPending
    {
        get { lock (_sync) return _pending.Count != 0; }
    }

    public bool Cancel(Guid commandId)
    {
        lock (_sync)
        {
            if (!_pending.TryGetValue(commandId, out var pending)) return false;
            if (pending.BatchId is { } batchId)
            {
                foreach (var id in _pending.Where(x => x.Value.BatchId == batchId).Select(x => x.Key).ToArray())
                {
                    _pending.Remove(id);
                    _timeoutReported.Remove(id);
                }
                _batches.Remove(batchId);
            }
            else
            {
                _pending.Remove(commandId);
                _timeoutReported.Remove(commandId);
            }
            return true;
        }
    }

    private sealed class BatchState(int expectedCommands)
    {
        public int ExpectedCommands { get; } = expectedCommands;
        public List<(PendingDeviceCommand Pending, DeviceCommandResult Result)> Items { get; } = [];
    }
}
