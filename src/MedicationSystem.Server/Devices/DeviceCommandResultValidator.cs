using MedicationSystem.Shared;

namespace MedicationSystem.Server.Devices;

public static class DeviceCommandResultValidator
{
    public static bool IsConsistent(DeviceCommand command, DeviceCommandResult result)
    {
        if (result.CommandId != command.CommandId || result.DeviceId != command.DeviceId || result.CellId != command.CellId)
            return false;
        if (!result.Success) return true;
        if (result.Cells.Count == 0 || result.Cells.Select(x => x.Id).Distinct().Count() != result.Cells.Count || result.Cells.Any(x => x.IsStateUnconfirmed))
            return false;

        var states = result.Cells.ToDictionary(x => x.Id, x => x.State);
        return command.Type switch
        {
            DeviceCommandType.Unlock => states.TryGetValue(command.CellId, out var unlocked) && unlocked == CellState.Unlocked &&
                                        states.Where(x => x.Key != command.CellId).All(x => x.Value == CellState.Blocked),
            DeviceCommandType.Lock => states.TryGetValue(command.CellId, out var blocked) && blocked == CellState.Blocked &&
                                      states.Values.All(x => x != CellState.Opened),
            DeviceCommandType.LockAll => states.Values.All(x => x == CellState.Blocked),
            _ => false
        };
    }
}
