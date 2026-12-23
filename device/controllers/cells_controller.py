from __future__ import annotations

from device.models.contracts import CellOperationResult, CellState
from device.physical.physical_device import PhysicalDevice


class CellsController:
    def __init__(self, device: PhysicalDevice) -> None:
        self.device = device
        self.cells_states = device.get_cells_states()
        self.available_cells: list[int] = []
        self.opened_cells: set[int] = set()
        self.selected_cell_id: int | None = None

    def add_available_cell(self, cell_id: int) -> bool:
        raise NotImplementedError

    def select_loading_cell(self, cell_id: int) -> CellOperationResult:
        raise NotImplementedError

    def unlock_selected_cell(self) -> CellOperationResult:
        raise NotImplementedError

    def unlock_next_available_cell(self) -> CellOperationResult:
        raise NotImplementedError

    def lock_cell(self, cell_id: int) -> CellOperationResult:
        raise NotImplementedError

    def unlock_cell(self, cell_id: int) -> CellOperationResult:
        raise NotImplementedError

    def lock_all_cells(self) -> CellOperationResult:
        raise NotImplementedError

    def on_cell_opened(self, cell_id: int, execution: bool) -> None:
        raise NotImplementedError

    def on_cell_closed(self, cell_id: int) -> CellOperationResult:
        raise NotImplementedError

    def has_open_cells(self) -> bool:
        raise NotImplementedError

    def get_cells_states(self) -> list[CellState]:
        raise NotImplementedError

    def get_selected_cell(self) -> int | None:
        raise NotImplementedError

    def clear_selection(self) -> None:
        raise NotImplementedError

    def reset_access(self) -> None:
        raise NotImplementedError

    def restore_access(
        self,
        available_cells: list[int],
        opened_cells: list[int],
        selected_cell_id: int | None,
    ) -> None:
        self.available_cells = available_cells.copy()
        self.opened_cells = set(opened_cells)
        self.selected_cell_id = selected_cell_id

    def reconcile_physical_states(self) -> None:
        self.cells_states = self.device.get_cells_states()
