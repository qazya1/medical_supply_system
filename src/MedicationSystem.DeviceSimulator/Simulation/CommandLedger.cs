using System.Collections.Concurrent;
using MedicationSystem.Shared;

namespace MedicationSystem.DeviceSimulator.Simulation;

/// <summary>Replays the original result for a repeated command id without repeating its physical effects.</summary>
public sealed class CommandLedger
{
    private readonly ConcurrentDictionary<Guid, Entry> _entries = new();

    public async Task<DeviceCommandResult> ExecuteOnceAsync(DeviceCommand command, Func<Task<DeviceCommandResult>> execute)
    {
        var candidate = new Entry(command, new Lazy<Task<DeviceCommandResult>>(execute, LazyThreadSafetyMode.ExecutionAndPublication));
        var entry = _entries.GetOrAdd(command.CommandId, candidate);
        if (entry.Command != command)
            return new(command.CommandId, command.DeviceId, command.CellId, false, "COMMAND_ID_CONFLICT", []);
        return await entry.Result.Value;
    }

    private sealed record Entry(DeviceCommand Command, Lazy<Task<DeviceCommandResult>> Result);
}
