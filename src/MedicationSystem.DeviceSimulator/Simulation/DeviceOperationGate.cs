using System.Collections.Concurrent;

namespace MedicationSystem.DeviceSimulator.Simulation;

/// <summary>Orders physical commands and manual door actions together for each virtual device.</summary>
public sealed class DeviceOperationGate
{
    private readonly ConcurrentDictionary<int, SemaphoreSlim> _devices = new();

    public async Task<T> RunExclusiveAsync<T>(int deviceId, Func<Task<T>> operation, CancellationToken cancellationToken = default)
    {
        var gate = _devices.GetOrAdd(deviceId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try { return await operation(); }
        finally { gate.Release(); }
    }
}
