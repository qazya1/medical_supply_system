from __future__ import annotations

from threading import RLock

from device.models.contracts import CellState
from device.physical.events_detector import PhysicalEventsDetector
from device.physical.physical_device import PhysicalDevice


class PhysicalDeviceInterface:
    def __init__(
        self,
        device: PhysicalDevice,
        detector: PhysicalEventsDetector,
        state_lock: RLock,
    ) -> None:
        self.device = device
        self.detector = detector
        self.state_lock = state_lock

    def push_button(self) -> None:
        with self.state_lock:
            self.detector.detect_pushing_button()

    def see_allow_led_state(self) -> bool:
        raise NotImplementedError

    def see_disable_led_state(self) -> bool:
        raise NotImplementedError

    def open_unlocked_cell(self, cell_id: int) -> bool:
        raise NotImplementedError

    def close_unlocked_cell(self, cell_id: int) -> bool:
        raise NotImplementedError

    def get_cells_states(self) -> list[CellState]:
        raise NotImplementedError
