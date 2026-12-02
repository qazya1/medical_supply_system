using System.Collections.Concurrent;
using System.Threading.Channels;
using MedicationSystem.Shared;

namespace MedicationSystem.Server.Devices;

/// <summary>Registers a pending command before asynchronously submitting it to the simulator.</summary>
public sealed class DeviceCommandSubmissionQueue : BackgroundService
{
    private readonly Channel<PendingDeviceCommand> _queue = Channel.CreateUnbounded<PendingDeviceCommand>(new UnboundedChannelOptions
    {
        SingleReader = false,
        SingleWriter = false
    });
    private readonly ConcurrentDictionary<int, SemaphoreSlim> _deviceGates = new();
    private readonly IServiceScopeFactory _scopes;
    private readonly PendingCommandRegistry _pending;
    private readonly ILogger<DeviceCommandSubmissionQueue> _logger;

    public DeviceCommandSubmissionQueue(IServiceScopeFactory scopes, PendingCommandRegistry pending, ILogger<DeviceCommandSubmissionQueue> logger)
    {
        _scopes = scopes;
        _pending = pending;
        _logger = logger;
    }

    public bool TryEnqueue(PendingDeviceCommand command)
    {
        _pending.Register(command);
        if (_queue.Writer.TryWrite(command)) return true;
        _pending.Cancel(command.Command.CommandId);
        return false;
    }

    public bool TryEnqueueBatch(Guid batchId, IReadOnlyList<PendingDeviceCommand> commands)
    {
        if (commands.Count == 0 || commands.Any(x => x.BatchId != batchId)) return false;
        _pending.RegisterBatch(batchId, commands.Count);
        try
        {
            foreach (var command in commands) _pending.Register(command);
            foreach (var command in commands)
                if (!_queue.Writer.TryWrite(command)) throw new InvalidOperationException("Command queue is closed.");
            return true;
        }
        catch
        {
            foreach (var command in commands) _pending.Cancel(command.Command.CommandId);
            return false;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Parallel.ForEachAsync(_queue.Reader.ReadAllAsync(stoppingToken),
            new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = stoppingToken }, SubmitOneAsync);
    }

    private async ValueTask SubmitOneAsync(PendingDeviceCommand pending, CancellationToken cancellationToken)
    {
        var gate = _deviceGates.GetOrAdd(pending.Command.DeviceId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            using var scope = _scopes.CreateScope();
            var api = scope.ServiceProvider.GetRequiredService<IRealDeviceConnector>();
            var accepted = await api.SubmitAsync(pending.Command, cancellationToken);
            if (accepted is not false) return; // true waits for callback; null is an uncertain transport result.

            var result = new DeviceCommandResult(pending.Command.CommandId, pending.Command.DeviceId,
                pending.Command.CellId, false, "DEVICE_REJECTED", [], DateTimeOffset.UtcNow);
            await scope.ServiceProvider.GetRequiredService<DeviceCommandResultProcessor>().ProcessAsync(result, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception ex) { _logger.LogError(ex, "Could not submit device command {CommandId}", pending.Command.CommandId); }
        finally { gate.Release(); }
    }
}

public sealed class PendingCommandTimeoutService(
    PendingCommandRegistry pending,
    IServiceScopeFactory scopes,
    ILogger<PendingCommandTimeoutService> logger,
    IConfiguration configuration) : BackgroundService
{
    private readonly int _checkMilliseconds = Math.Clamp(configuration.GetValue("DeviceCommandTimeoutCheckMilliseconds", 250), 50, 10_000);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(_checkMilliseconds));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                var expired = pending.TakeExpired(DateTimeOffset.UtcNow);
                foreach (var item in expired)
                {
                    try
                    {
                        using var scope = scopes.CreateScope();
                        var result = new DeviceCommandResult(item.Command.CommandId, item.Command.DeviceId,
                            item.Command.CellId, false, "TIMEOUT", [], DateTimeOffset.UtcNow);
                        await scope.ServiceProvider.GetRequiredService<DeviceCommandResultProcessor>().ProcessAsync(result, stoppingToken);
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
                    catch (Exception ex) { logger.LogError(ex, "Could not resolve timed out device command {CommandId}", item.Command.CommandId); }
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
