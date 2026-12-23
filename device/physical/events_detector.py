from __future__ import annotations

from typing import TYPE_CHECKING

from device.models.contracts import PhysicalEvent, PhysicalEventType

if TYPE_CHECKING:
    from device.controllers.device_controller import DeviceController


class PhysicalEventsDetector:
    def __init__(self, device: DeviceController) -> None:
        self.device = device

    def detect_pushing_button(self) -> bool:
        return self.device.receive_physical_event(
            PhysicalEvent(PhysicalEventType.BUTTON_PRESSED)
        )

    def can_open_cell(self, cell_id: int) -> bool:
        return self.device.can_open_cell(cell_id)

    def detect_opening_unlocked_cell(self, cell_id: int) -> bool:
        return self.device.receive_physical_event(
            PhysicalEvent(PhysicalEventType.OPENED_UNLOCKED_CELL, cell_id)
        )

    def detect_closing_unlocked_cell(self, cell_id: int) -> bool:
        return self.device.receive_physical_event(
            PhysicalEvent(PhysicalEventType.CLOSED_UNLOCKED_CELL, cell_id)
        )
