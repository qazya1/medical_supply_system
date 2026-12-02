using System.Collections.Concurrent;
using MedicationSystem.Shared;

namespace MedicationSystem.DeviceSimulator.Simulation;

public sealed record CellTransition(int DeviceId, int CellId, CellState State);
public sealed record MachineResult(bool Success, string? Error, IReadOnlyList<CellTransition> Transitions);

/// <summary>Serializes physical cell changes per device and returns only committed state transitions.</summary>
public sealed class CellMachine
{
    private readonly ConcurrentDictionary<int, DeviceState> _devices = new();

    public CellMachine(int deviceCount = 3, int cellsPerDevice = 4)
    {
        for (var device = 1; device <= deviceCount; device++)
        {
            var states = Enumerable.Range(1, cellsPerDevice)
                .Select(local => (CellId: (device - 1) * cellsPerDevice + local, State: CellState.Blocked))
                .ToDictionary(x => x.CellId, x => x.State);
            _devices[device] = new DeviceState(states);
        }
    }

    public IReadOnlyList<CellTransition> ReadAll()
    {
        var snapshot = new List<CellTransition>();
        foreach (var (deviceId, device) in _devices.OrderBy(x => x.Key))
        {
            device.Gate.Wait();
            try
            {
                snapshot.AddRange(device.States.OrderBy(x => x.Key)
                    .Select(cell => new CellTransition(deviceId, cell.Key, cell.Value)));
            }
            finally { device.Gate.Release(); }
        }
        return snapshot;
    }

    public async Task<MachineResult> UnlockAsync(int deviceId, int cellId, bool allowSwitch)
    {
        if (!_devices.TryGetValue(deviceId, out var device)) return Failed("DEVICE_NOT_FOUND");
        await device.Gate.WaitAsync();
        try
        {
            if (!device.States.TryGetValue(cellId, out var current)) return Failed("CELL_NOT_FOUND");
            if (device.States.Values.Any(x => x == CellState.Opened)) return Failed("DOOR_OPEN");
            if (!allowSwitch && device.States.Any(x => x.Key != cellId && x.Value != CellState.Blocked)) return Failed("DEVICE_BUSY");
            var changed = new List<CellTransition>();
            if (allowSwitch)
            {
                foreach (var (otherId, state) in device.States.ToArray())
                    if (otherId != cellId && state == CellState.Unlocked)
                    {
                        device.States[otherId] = CellState.Blocked;
                        changed.Add(new(deviceId, otherId, CellState.Blocked));
                    }
            }
            if (current != CellState.Unlocked)
            {
                device.States[cellId] = CellState.Unlocked;
                changed.Add(new(deviceId, cellId, CellState.Unlocked));
            }
            return new(true, null, changed);
        }
        finally { device.Gate.Release(); }
    }

    public async Task<MachineResult> OpenAsync(int deviceId, int cellId)
    {
        if (!_devices.TryGetValue(deviceId, out var device)) return Failed("DEVICE_NOT_FOUND");
        await device.Gate.WaitAsync();
        try
        {
            if (!device.States.TryGetValue(cellId, out var state)) return Failed("CELL_NOT_FOUND");
            if (state != CellState.Unlocked) return Failed("INVALID_TRANSITION");
            if (device.States.Any(x => x.Key != cellId && x.Value != CellState.Blocked)) return Failed("DEVICE_BUSY");
            device.States[cellId] = CellState.Opened;
            return new(true, null, [new(deviceId, cellId, CellState.Opened)]);
        }
        finally { device.Gate.Release(); }
    }

    public async Task<MachineResult> CloseAsync(int deviceId, int cellId)
    {
        if (!_devices.TryGetValue(deviceId, out var device)) return Failed("DEVICE_NOT_FOUND");
        await device.Gate.WaitAsync();
        try
        {
            if (!device.States.TryGetValue(cellId, out var state)) return Failed("CELL_NOT_FOUND");
            if (state != CellState.Opened) return Failed("INVALID_TRANSITION");
            device.States[cellId] = CellState.Unlocked;
            return new(true, null, [new(deviceId, cellId, CellState.Unlocked)]);
        }
        finally { device.Gate.Release(); }
    }

    public async Task<MachineResult> LockAsync(int deviceId, int cellId)
    {
        if (!_devices.TryGetValue(deviceId, out var device)) return Failed("DEVICE_NOT_FOUND");
        await device.Gate.WaitAsync();
        try
        {
            if (!device.States.TryGetValue(cellId, out var state)) return Failed("CELL_NOT_FOUND");
            if (device.States.Values.Any(x => x == CellState.Opened)) return Failed("DOOR_OPEN");
            if (state == CellState.Blocked) return new(true, null, []);
            device.States[cellId] = CellState.Blocked;
            return new(true, null, [new(deviceId, cellId, CellState.Blocked)]);
        }
        finally { device.Gate.Release(); }
    }

    public async Task<MachineResult> LockAllAsync(int deviceId)
    {
        if (!_devices.TryGetValue(deviceId, out var device)) return Failed("DEVICE_NOT_FOUND");
        await device.Gate.WaitAsync();
        try
        {
            if (device.States.Values.Any(x => x == CellState.Opened)) return Failed("DOOR_OPEN");
            var changed = new List<CellTransition>();
            foreach (var cellId in device.States.Where(x => x.Value == CellState.Unlocked).Select(x => x.Key).ToArray())
            {
                device.States[cellId] = CellState.Blocked;
                changed.Add(new(deviceId, cellId, CellState.Blocked));
            }
            return new(true, null, changed);
        }
        finally { device.Gate.Release(); }
    }

    private static MachineResult Failed(string error) => new(false, error, []);

    private sealed class DeviceState(Dictionary<int, CellState> states)
    {
        public Dictionary<int, CellState> States { get; } = states;
        public SemaphoreSlim Gate { get; } = new(1, 1);
    }
}
