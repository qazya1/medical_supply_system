using MedicationSystem.Server.Devices;
using MedicationSystem.Shared;

namespace MedicationSystem.Tests;

public sealed class PendingCommandTests
{
    [Fact]
    public void BatchCompletesOnlyAfterEveryMatchingCommandResult()
    {
        var registry = new PendingCommandRegistry();
        var batchId = Guid.NewGuid();
        registry.RegisterBatch(batchId, 2);
        var first = Pending(1, batchId);
        var second = Pending(2, batchId);
        registry.Register(first);
        registry.Register(second);

        var mismatched = registry.AcceptResult(Result(first) with { DeviceId = 99 });
        Assert.Equal(CommandResultDisposition.Mismatched, mismatched.Disposition);
        Assert.True(registry.IsPending(first.Command.CommandId));

        var firstResult = Result(first);
        var acceptedFirst = registry.AcceptResult(firstResult);
        Assert.Equal(CommandResultDisposition.Accepted, acceptedFirst.Disposition);
        Assert.Null(acceptedFirst.CompletedBatch);
        Assert.Equal(CommandResultDisposition.Duplicate, registry.AcceptResult(firstResult).Disposition);

        var completed = registry.AcceptResult(Result(second));
        Assert.NotNull(completed.CompletedBatch);
        Assert.Equal(batchId, completed.CompletedBatch!.BatchId);
        Assert.Equal(2, completed.CompletedBatch.Items.Count);
        Assert.Empty(registry.TakeExpired(DateTimeOffset.UtcNow.AddDays(1)));
    }

    [Fact]
    public void ExpiredCommandCanBeResolvedAsUnknownWithoutCompletingEarlyBatch()
    {
        var registry = new PendingCommandRegistry();
        var batchId = Guid.NewGuid();
        registry.RegisterBatch(batchId, 2);
        var expired = Pending(1, batchId, DateTimeOffset.UtcNow.AddSeconds(-1));
        var live = Pending(2, batchId, DateTimeOffset.UtcNow.AddMinutes(1));
        registry.Register(expired);
        registry.Register(live);

        Assert.Single(registry.TakeExpired(DateTimeOffset.UtcNow));
        Assert.Empty(registry.TakeExpired(DateTimeOffset.UtcNow));
        var timeout = new DeviceCommandResult(expired.Command.CommandId, expired.Command.DeviceId,
            expired.Command.CellId, false, "TIMEOUT", [], DateTimeOffset.UtcNow);
        Assert.Null(registry.AcceptResult(timeout).CompletedBatch);
        Assert.True(registry.IsPending(live.Command.CommandId));

        var final = registry.AcceptResult(Result(live));
        Assert.Equal(2, final.CompletedBatch!.Items.Count);
        Assert.Contains(final.CompletedBatch.Items, x => x.Result.Error == "TIMEOUT");
    }

    private static PendingDeviceCommand Pending(int deviceId, Guid? batchId, DateTimeOffset? deadline = null)
    {
        var command = new DeviceCommand(Guid.NewGuid(), deviceId, deviceId, DeviceCommandType.LockAll);
        return new(command, Guid.NewGuid(), DeviceCommandPurpose.LoadingComplete, 7, 2,
            deadline ?? DateTimeOffset.UtcNow.AddMinutes(1), BatchId: batchId);
    }

    private static DeviceCommandResult Result(PendingDeviceCommand pending) => new(
        pending.Command.CommandId, pending.Command.DeviceId, pending.Command.CellId, true, null,
        [new CellInfo(pending.Command.CellId, CellState.Blocked, false)], DateTimeOffset.UtcNow);
}
