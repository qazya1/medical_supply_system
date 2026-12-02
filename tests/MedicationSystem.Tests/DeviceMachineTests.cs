extern alias Simulator;

using MedicationSystem.Shared;
using MedicationSystem.Server.Devices;
using CellMachine = Simulator::MedicationSystem.DeviceSimulator.Simulation.CellMachine;
using CommandLedger = Simulator::MedicationSystem.DeviceSimulator.Simulation.CommandLedger;
using DeviceOperationGate = Simulator::MedicationSystem.DeviceSimulator.Simulation.DeviceOperationGate;

namespace MedicationSystem.Tests;

public sealed class DeviceMachineTests
{
    [Fact]
    public async Task EnforcesLoadingSwitchAndManualDoorTransitions()
    {
        var machine = new CellMachine();
        Assert.False((await machine.OpenAsync(1, 1)).Success);

        Assert.True((await machine.UnlockAsync(1, 1, allowSwitch: false)).Success);
        Assert.False((await machine.UnlockAsync(1, 2, allowSwitch: false)).Success);

        Assert.True((await machine.OpenAsync(1, 1)).Success);
        Assert.False((await machine.UnlockAsync(1, 2, allowSwitch: true)).Success); // open doors block switching
        Assert.False((await machine.LockAsync(1, 1)).Success); // OPENED -> BLOCKED is forbidden
        Assert.True((await machine.CloseAsync(1, 1)).Success);

        var switched = await machine.UnlockAsync(1, 2, allowSwitch: true);
        Assert.True(switched.Success);
        Assert.Contains(switched.Transitions, x => x.CellId == 1 && x.State == CellState.Blocked);
        Assert.Contains(switched.Transitions, x => x.CellId == 2 && x.State == CellState.Unlocked);
        Assert.Equal(1, machine.ReadAll().Count(x => x.DeviceId == 1 && x.State != CellState.Blocked));
    }

    [Fact]
    public async Task SerializesCommandsPerDeviceAndKeepsOtherDevicesIndependent()
    {
        var machine = new CellMachine();
        var sameDevice = await Task.WhenAll(
            machine.UnlockAsync(1, 1, allowSwitch: false),
            machine.UnlockAsync(1, 2, allowSwitch: false));
        Assert.Single(sameDevice, x => x.Success);
        Assert.Single(sameDevice, x => !x.Success);

        var otherDevice = await machine.UnlockAsync(2, 5, allowSwitch: false);
        Assert.True(otherDevice.Success);
        Assert.Equal(1, machine.ReadAll().Count(x => x.DeviceId == 2 && x.State != CellState.Blocked));
    }

    [Fact]
    public async Task LockAllIsAtomicAndRejectsAnOpenDoor()
    {
        var machine = new CellMachine();
        Assert.True((await machine.UnlockAsync(1, 1, allowSwitch: false)).Success);
        Assert.True((await machine.UnlockAsync(1, 2, allowSwitch: true)).Success);
        var blocked = await machine.LockAllAsync(1);
        Assert.True(blocked.Success);
        Assert.Single(blocked.Transitions);
        Assert.All(machine.ReadAll().Where(x => x.DeviceId == 1), x => Assert.Equal(CellState.Blocked, x.State));

        Assert.True((await machine.UnlockAsync(1, 1, allowSwitch: false)).Success);
        Assert.True((await machine.OpenAsync(1, 1)).Success);
        var rejected = await machine.LockAllAsync(1);
        Assert.False(rejected.Success);
        Assert.Equal("DOOR_OPEN", rejected.Error);
        Assert.Equal(CellState.Opened, Assert.Single(machine.ReadAll(), x => x.DeviceId == 1 && x.CellId == 1).State);
    }

    [Fact]
    public async Task RepeatedCommandIdReplaysResultWithoutRepeatingPhysicalOperation()
    {
        var ledger = new CommandLedger();
        var machine = new CellMachine();
        var command = new DeviceCommand(Guid.NewGuid(), 1, 1, DeviceCommandType.Unlock);
        var executions = 0;
        Task<DeviceCommandResult> Execute()
        {
            executions++;
            return Unlock();
        }
        async Task<DeviceCommandResult> Unlock()
        {
            var result = await machine.UnlockAsync(1, 1, allowSwitch: false);
            return new(command.CommandId, 1, 1, result.Success, result.Error,
                machine.ReadAll().Where(x => x.DeviceId == 1).Select(x => new CellInfo(x.CellId, x.State, false)).ToArray());
        }

        var first = await ledger.ExecuteOnceAsync(command, Execute);
        var retry = await ledger.ExecuteOnceAsync(command, Execute);
        var conflicting = await ledger.ExecuteOnceAsync(command with { CellId = 2 }, Execute);

        Assert.True(first.Success);
        Assert.Equal(first, retry);
        Assert.Equal(1, executions);
        Assert.Equal("COMMAND_ID_CONFLICT", conflicting.Error);
        Assert.Equal(1, machine.ReadAll().Count(x => x.DeviceId == 1 && x.State != CellState.Blocked));
    }

    [Fact]
    public async Task ManualDoorEventWaitsUntilDeviceCommandAndItsCallbackFinish()
    {
        var gate = new DeviceOperationGate();
        var commandEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishCommand = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var order = new List<string>();
        var command = gate.RunExclusiveAsync(3, async () =>
        {
            commandEntered.SetResult();
            await finishCommand.Task;
            order.Add("command-result-acknowledged");
            return true;
        });
        await commandEntered.Task.WaitAsync(TimeSpan.FromSeconds(1));

        var manualEvent = gate.RunExclusiveAsync(3, () =>
        {
            order.Add("manual-door-event");
            return Task.FromResult(true);
        });
        await Task.Delay(20);
        Assert.False(manualEvent.IsCompleted);
        finishCommand.SetResult();
        await Task.WhenAll(command, manualEvent);
        Assert.Equal(["command-result-acknowledged", "manual-door-event"], order);
    }

    [Fact]
    public void CommandResultsMustMatchCommandAndPhysicalState()
    {
        var command = new DeviceCommand(Guid.NewGuid(), 1, 1, DeviceCommandType.Unlock);
        var consistent = new DeviceCommandResult(command.CommandId, 1, 1, true, null,
        [
            new CellInfo(1, CellState.Unlocked, false),
            new CellInfo(2, CellState.Blocked, false)
        ]);
        Assert.True(DeviceCommandResultValidator.IsConsistent(command, consistent));
        Assert.False(DeviceCommandResultValidator.IsConsistent(command with { CommandId = Guid.NewGuid() }, consistent));
        Assert.False(DeviceCommandResultValidator.IsConsistent(command, consistent with
        {
            Cells = [new CellInfo(1, CellState.Unlocked, false), new CellInfo(2, CellState.Unlocked, false)]
        }));
        Assert.False(DeviceCommandResultValidator.IsConsistent(command, consistent with
        {
            Cells = [new CellInfo(1, CellState.Blocked, true)]
        }));
    }
}
