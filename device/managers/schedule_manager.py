from datetime import datetime

from device.models.contracts import Schedule, ScheduleEntry
from device.storage.memory_driver import MemoryDriver


class ScheduleManager:
    def __init__(self, memory_driver: MemoryDriver, cell_count: int) -> None:
        self.memory_driver = memory_driver
        self.cell_count = cell_count
        self.schedule: Schedule | None = None

    def get_schedule(self) -> Schedule | None:
        raise NotImplementedError

    def set_schedule(self, schedule: Schedule) -> None:
        raise NotImplementedError

    def finish_schedule(self, schedule_id: int) -> None:
        raise NotImplementedError

    def validate_schedule(self, schedule: Schedule) -> bool:
        raise NotImplementedError

    def restore_schedule(self) -> None:
        raise NotImplementedError

    def get_due_entries(self, current_time: datetime) -> list[ScheduleEntry]:
        raise NotImplementedError
