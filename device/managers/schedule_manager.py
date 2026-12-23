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
        self.schedule = schedule

    def finish_schedule(self, schedule_id: int) -> None:
        if self.schedule is None or self.schedule.id != schedule_id:
            raise ValueError("Invalid current schedule ID.")
        self.schedule = None

    def write_schedule(self) -> None:
        if self.schedule is None:
            self.memory_driver.delete_schedule()
        else:
            self.memory_driver.write_schedule(self.schedule)

    def validate_schedule(self, schedule: Schedule) -> bool:
        if (
            type(schedule.id) is not int
            or not 1 <= schedule.id <= (1 << 63) - 1
        ):
            return False
        if not 1 <= len(schedule.entries) <= self.cell_count:
            return False

        cell_ids = [entry.cell_id for entry in schedule.entries]
        times = [entry.appointment_time for entry in schedule.entries]
        return (
            all(
                type(cell) is int and 1 <= cell <= self.cell_count
                for cell in cell_ids
            )
            and len(set(cell_ids)) == len(cell_ids)
            and all(
                isinstance(time, datetime) and time.tzinfo is None
                for time in times
            )
            and times == sorted(times)
        )

    def restore_schedule(self) -> None:
        schedule = self.memory_driver.read_schedule()
        if schedule is not None and not self.validate_schedule(schedule):
            raise ValueError(
                "Stored schedule contains invalid cells or appointment times."
            )
        self.schedule = schedule

    def get_due_entries(self, current_time: datetime) -> list[ScheduleEntry]:
        if self.schedule is None:
            return []
        return [
            entry
            for entry in self.schedule.entries
            if entry.appointment_time <= current_time
        ]
