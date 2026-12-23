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

    def push_button(self) -> bool:
        with self.state_lock:
            return self.detector.detect_pushing_button()

    def see_allow_led_state(self) -> bool:
        with self.state_lock:
            return self.device.see_allow_led_state()

    def see_disable_led_state(self) -> bool:
        with self.state_lock:
            return self.device.see_disable_led_state()

    def see_intake_signal(self) -> bool:
        with self.state_lock:
            return self.device.see_intake_signal()

    def open_unlocked_cell(self, cell_id: int) -> bool:
        with self.state_lock:
            if (
                not self.detector.can_open_cell(cell_id)
                or not self.device.simulate_cell_opening(cell_id)
            ):
                return False
            return self.detector.detect_opening_unlocked_cell(cell_id)

    def close_unlocked_cell(self, cell_id: int) -> bool:
        with self.state_lock:
            if not self.device.simulate_cell_closing(cell_id):
                return False
            return self.detector.detect_closing_unlocked_cell(cell_id)

    def get_cells_states(self) -> list[CellState]:
        with self.state_lock:
            return self.device.get_cells_states()
