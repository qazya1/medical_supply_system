from __future__ import annotations

from typing import TYPE_CHECKING

if TYPE_CHECKING:
    from device.controllers.device_controller import DeviceController


class PhysicalEventsDetector:
    def __init__(self, device: DeviceController) -> None:
        self.device = device

    def detect_pushing_button(self) -> None:
        raise NotImplementedError

    def detect_opening_unlocked_cell(self, cell_id: int) -> None:
        raise NotImplementedError

    def detect_closing_unlocked_cell(self, cell_id: int) -> None:
        raise NotImplementedError
