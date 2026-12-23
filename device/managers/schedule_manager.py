from datetime import datetime

from device.models.contracts import Schedule, ScheduleEntry
from device.storage.memory_driver import MemoryDriver


class ScheduleManager:
    def __init__(self, memory_driver: MemoryDriver, cell_count: int) -> None:
        self.memory_driver = memory_driver
        self.cell_count = cell_count
        self.schedule: Schedule | None = None

    def get_schedule(self) -> Schedule | None:
        return self.schedule

    def set_schedule(self, schedule: Schedule) -> None:
        raise NotImplementedError

    def finish_schedule(self, schedule_id: int) -> None:
        raise NotImplementedError

    def validate_schedule(self, schedule: Schedule) -> bool:
        raise NotImplementedError

    def restore_schedule(self) -> None:
        schedule = self.memory_driver.read_schedule()
        if schedule is not None:
            cell_ids = [entry.cell_id for entry in schedule.entries]
            times = [entry.appointment_time for entry in schedule.entries]
            if (
                not cell_ids
                or any(
                    type(cell) is not int or not 1 <= cell <= self.cell_count
                    for cell in cell_ids
                )
                or len(set(cell_ids)) != len(cell_ids)
                or any(time.tzinfo is not None for time in times)
                or times != sorted(times)
            ):
                raise ValueError(
                    "Stored schedule contains invalid cells or appointment times."
                )
        self.schedule = schedule

    def get_due_entries(self, current_time: datetime) -> list[ScheduleEntry]:
        raise NotImplementedError
