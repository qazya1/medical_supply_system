import logging
from collections.abc import Callable
from datetime import datetime, timedelta
from threading import Event, Lock, Thread, current_thread
from time import monotonic

_logger = logging.getLogger(__name__)


class DeviceTimer:
    def __init__(self, on_tick: Callable[[], None] | None = None) -> None:
        self.on_tick = on_tick
        self._base_time = datetime.now()
        self._base_monotonic_time = monotonic()
        self._has_offset = False
        self._clock_lock = Lock()
        self._stop_event = Event()
        self._thread: Thread | None = None
        self._thread_lock = Lock()

    def get_time(self) -> datetime:
        with self._clock_lock:
            elapsed = monotonic() - self._base_monotonic_time
            return self._base_time + timedelta(seconds=elapsed)

    def set_time(self, new_time: datetime) -> None:
        with self._clock_lock:
            self._base_time = new_time
            self._base_monotonic_time = monotonic()
            self._has_offset = True

    def restore_clock(self, offset: float | None) -> None:
        if offset is None:
            with self._clock_lock:
                self._base_time = datetime.now()
                self._base_monotonic_time = monotonic()
                self._has_offset = False
        else:
            self.set_time(datetime.now() + timedelta(seconds=offset))

    def get_clock_offset(self) -> float | None:
        with self._clock_lock:
            if not self._has_offset:
                return None
            elapsed = monotonic() - self._base_monotonic_time
            virtual_time = self._base_time + timedelta(seconds=elapsed)
            return (virtual_time - datetime.now()).total_seconds()

    def start(self) -> None:
        with self._thread_lock:
            if self._thread is not None and self._thread.is_alive():
                return
            self._stop_event.clear()
            self._thread = Thread(target=self.run, name="device-timer")
            self._thread.start()

    def run(self) -> None:
        while not self._stop_event.wait(0.5):
            if self.on_tick is not None:
                try:
                    self.on_tick()
                except Exception:
                    _logger.exception("Device timer callback failed.")

    def stop(self) -> None:
        with self._thread_lock:
            self._stop_event.set()
            thread = self._thread
        if thread is not None and thread is not current_thread():
            thread.join()
