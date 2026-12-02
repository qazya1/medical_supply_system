using MedicationSystem.Shared;

namespace MedicationSystem.DeviceSimulator.Simulation;

/// <summary>HTTP boundary used by the simulator to report physical events and command results.</summary>
public interface ISimulatorTransport
{
    Task<bool> PublishTransitionAsync(CellTransition transition, CancellationToken cancellationToken = default);
    Task<bool> PublishCommandResultAsync(DeviceCommandResult result, CancellationToken cancellationToken = default);
    Task<DateTimeOffset> GetEventTimeAsync(bool useDevelopmentClock, CancellationToken cancellationToken = default);
}
