using Client.Core;

namespace Client.Infrastructure;

public sealed class EventStorage : IEventStorage
{
    private readonly LocalDatabase _database;

    public EventStorage(LocalDatabase database)
    {
        _database = database;
    }

    public Task<IReadOnlyList<DeviceEvent>> SaveEventsAsync(IReadOnlyList<DeviceEvent> events) =>
        throw new NotImplementedException();

    public Task<IReadOnlyList<DeviceEvent>> ReadEventsAsync(long? scheduleId, int? cellId) =>
        throw new NotImplementedException();
}
