from __future__ import annotations

from collections.abc import Callable
from datetime import datetime
from threading import Event, Thread


class DeviceTimer:
    def __init__(self, on_tick: Callable[[], None]) -> None:
        self.on_tick = on_tick
        self.base_time = datetime.now()
        self.base_monotonic_time = 0.0
        self.stop_event = Event()
        self.thread: Thread | None = None

    def get_time(self) -> datetime:
        raise NotImplementedError

    def set_time(self, new_time: datetime) -> None:
        raise NotImplementedError

    def restore_clock(self, offset: float | None) -> None:
        raise NotImplementedError

    def get_clock_offset(self) -> float | None:
        raise NotImplementedError

    def start(self) -> None:
        raise NotImplementedError

    def run(self) -> None:
        raise NotImplementedError

    def stop(self) -> None:
        raise NotImplementedError
