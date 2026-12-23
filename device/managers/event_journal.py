from device.models.contracts import DeviceEvent
from device.storage.memory_driver import MemoryDriver


class EventJournal:
    def __init__(self, memory_driver: MemoryDriver) -> None:
        self.memory_driver = memory_driver

    def register_event(self, event: DeviceEvent) -> int:
        raise NotImplementedError

    def get_pending_events(self, limit: int) -> list[DeviceEvent]:
        raise NotImplementedError

    def acknowledge_events(self, event_ids: list[int]) -> None:
        raise NotImplementedError
