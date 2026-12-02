using System.Collections.Concurrent;
using MedicationSystem.Shared;

namespace MedicationSystem.Server.Devices;

/// <summary>In-memory event ID ledger; retained for the lifetime of the local server process.</summary>
public sealed class DeviceEventDeduplicator
{
    private readonly ConcurrentDictionary<Guid, CellStateChangedEvent> _events = new();

    public EventDisposition TryAccept(CellStateChangedEvent stateEvent)
    {
        if (stateEvent.EventId == Guid.Empty) return EventDisposition.Invalid;
        if (_events.TryAdd(stateEvent.EventId, stateEvent)) return EventDisposition.New;
        return _events.TryGetValue(stateEvent.EventId, out var original) && original == stateEvent
            ? EventDisposition.Duplicate
            : EventDisposition.Conflict;
    }

    public void Forget(Guid eventId) => _events.TryRemove(eventId, out _);
}

public enum EventDisposition { Invalid, New, Duplicate, Conflict }
