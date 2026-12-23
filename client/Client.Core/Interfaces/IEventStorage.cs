namespace Client.Core;

public interface IEventStorage
{
    Task<IReadOnlyList<DeviceEvent>> SaveEventsAsync(IReadOnlyList<DeviceEvent> events);
    Task<IReadOnlyList<DeviceEvent>> ReadEventsAsync(long? scheduleId, int? cellId);
}
