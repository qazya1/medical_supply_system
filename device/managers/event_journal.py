from device.models.contracts import DeviceEvent
from device.storage.memory_driver import MemoryDriver


class EventJournal:
    def __init__(self, memory_driver: MemoryDriver) -> None:
        self.memory_driver = memory_driver

    def register_event(self, event: DeviceEvent) -> int:
        return self.memory_driver.append_event(event)

    def get_pending_events(self, limit: int) -> list[DeviceEvent]:
        return self.memory_driver.read_pending_events(limit)

    def acknowledge_events(self, event_ids: list[int]) -> None:
        if not event_ids:
            return

        with self.memory_driver.transaction():
            for event_id in event_ids:
                self.memory_driver.acknowledge_event(event_id)
