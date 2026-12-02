using System.Threading.Channels;
using MedicationSystem.Shared;

namespace MedicationSystem.DeviceSimulator.Simulation;

/// <summary>Executes accepted commands off the HTTP request and reports each result independently.</summary>
public sealed class SimulatorCommandQueue : BackgroundService
{
    private readonly Channel<DeviceCommand> _queue = Channel.CreateBounded<DeviceCommand>(new BoundedChannelOptions(256)
    {
        FullMode = BoundedChannelFullMode.Wait,
        SingleReader = false,
        SingleWriter = false
    });
    private readonly DeviceOperationGate _deviceGate;
    private readonly CellMachine _machine;
    private readonly FaultController _faults;
    private readonly CommandLedger _ledger;
    private readonly ISimulatorTransport _transport;
    private readonly int _timeoutMs;
    private readonly ILogger<SimulatorCommandQueue> _logger;

    public SimulatorCommandQueue(CellMachine machine, FaultController faults, CommandLedger ledger, DeviceOperationGate deviceGate,
        ISimulatorTransport transport, IConfiguration configuration, ILogger<SimulatorCommandQueue> logger)
    {
        _machine = machine;
        _faults = faults;
        _ledger = ledger;
        _deviceGate = deviceGate;
        _transport = transport;
        _timeoutMs = Math.Clamp(configuration.GetValue("Simulator:CommandTimeoutSeconds", 10), 1, 120) * 1000;
        _logger = logger;
    }

    public bool TryEnqueue(DeviceCommand command) => _queue.Writer.TryWrite(command);

    public Task<T> ExecuteManualAsync<T>(int deviceId, Func<Task<T>> operation, CancellationToken cancellationToken = default) =>
        _deviceGate.RunExclusiveAsync(deviceId, operation, cancellationToken);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Parallel.ForEachAsync(_queue.Reader.ReadAllAsync(stoppingToken),
            new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = stoppingToken }, ProcessOneAsync);
    }

    private async ValueTask ProcessOneAsync(DeviceCommand command, CancellationToken cancellationToken)
    {
        try
        {
            await _deviceGate.RunExclusiveAsync(command.DeviceId, async () =>
            {
                var result = await _ledger.ExecuteOnceAsync(command, () => ExecutePhysicalAsync(command, cancellationToken));
                if (result.Error is "TIMEOUT" or "CALLBACK_UNCONFIRMED") return true;
                if (!await PublishResultWithRetryAsync(result, cancellationToken))
                    _logger.LogWarning("Command result callback {CommandId} could not be acknowledged by the server", command.CommandId);
                return true;
            }, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception ex) { _logger.LogError(ex, "Simulator command {CommandId} failed", command.CommandId); }
    }

    private async Task<DeviceCommandResult> ExecutePhysicalAsync(DeviceCommand command, CancellationToken cancellationToken)
    {
        var fault = _faults.TakeNext();
        if (fault.Mode == FaultMode.RejectNext)
            return Result(command, false, "DEVICE_REJECTED");
        if (fault.DelayMilliseconds > 0 && fault.Mode != FaultMode.TimeoutNextCommand)
            await Task.Delay(fault.DelayMilliseconds, cancellationToken);

        var machineResult = command.Type switch
        {
            DeviceCommandType.Unlock => await _machine.UnlockAsync(command.DeviceId, command.CellId, command.AllowSwitch),
            DeviceCommandType.Lock => await _machine.LockAsync(command.DeviceId, command.CellId),
            DeviceCommandType.LockAll => await _machine.LockAllAsync(command.DeviceId),
            _ => new MachineResult(false, "UNKNOWN_COMMAND", [])
        };
        if (!machineResult.Success) return Result(command, false, machineResult.Error);

        if (fault.Mode == FaultMode.TimeoutNextCommand)
        {
            await Task.Delay(Math.Max(fault.DelayMilliseconds, _timeoutMs + 250), cancellationToken);
            return Result(command, false, "TIMEOUT");
        }
        if (fault.Mode == FaultMode.DropNextCallback) return Result(command, false, "CALLBACK_UNCONFIRMED");
        return Result(command, true, null);
    }

    private DeviceCommandResult Result(DeviceCommand command, bool success, string? error) => new(
        command.CommandId,
        command.DeviceId,
        command.CellId,
        success,
        error,
        _machine.ReadAll().Where(x => x.DeviceId == command.DeviceId)
            .Select(x => new CellInfo(x.CellId, x.State, false)).ToArray(),
        DateTimeOffset.UtcNow);

    private async Task<bool> PublishResultWithRetryAsync(DeviceCommandResult result, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                if (await _transport.PublishCommandResultAsync(result, cancellationToken)) return true;
            }
            catch (HttpRequestException) { }
            if (attempt < 3) await Task.Delay(TimeSpan.FromMilliseconds(250 * (attempt + 1)), cancellationToken);
        }
        return false;
    }
}
