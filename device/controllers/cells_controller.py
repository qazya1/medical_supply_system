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
        if (
            not self.device.is_valid_cell(cell_id)
            or cell_id in self.available_cells
        ):
            return False

        if cell_id not in self.opened_cells:
            for index, available in enumerate(self.available_cells):
                if available in self.opened_cells:
                    self.available_cells.insert(index, cell_id)
                    return True

        self.available_cells.append(cell_id)
        return True

    def select_loading_cell(self, cell_id: int) -> CellOperationResult:
        if not self.device.is_valid_cell(cell_id):
            return CellOperationResult(False, [], "INVALID_DATA")
        if self.selected_cell_id == cell_id:
            return CellOperationResult(True, [])

        result = self.lock_all_cells()
        if result.success:
            self.selected_cell_id = cell_id
        return result

    def unlock_selected_cell(self) -> CellOperationResult:
        if self.selected_cell_id is None:
            return CellOperationResult(False, [], "INVALID_DATA")
        return self.unlock_cell(self.selected_cell_id)

    def unlock_next_available_cell(self) -> CellOperationResult:
        if self.has_open_cells():
            return CellOperationResult(False, [], "CELL_OPEN")
        if not self.available_cells:
            return CellOperationResult(False, [], "INVALID_DATA")

        previous = self.selected_cell_id
        index = 0
        if previous in self.available_cells:
            index = (self.available_cells.index(previous) + 1) % len(
                self.available_cells
            )
        target = self.available_cells[index]
        changes = []
        if previous is not None and previous != target:
            locked = self.lock_cell(previous)
            if not locked.success:
                self.restore_execution_selection()
                return locked
            changes.extend(locked.changes)

        unlocked = self.unlock_cell(target)
        self.restore_execution_selection()
        return CellOperationResult(
            unlocked.success,
            changes + unlocked.changes,
            unlocked.error,
            unlocked.failed_cell_id,
        )

    def lock_cell(self, cell_id: int) -> CellOperationResult:
        if not self.device.is_valid_cell(cell_id):
            return CellOperationResult(False, [], "INVALID_DATA")
        state = self.device.get_cell_state(cell_id)
        if state == CellState.OPENED:
            return CellOperationResult(False, [], "CELL_OPEN")
        if state == CellState.LOCKED:
            return CellOperationResult(True, [])

        before = self.device.get_cells_states()
        locked = self.device.lock_cell(cell_id) and (
            self.device.get_cell_state(cell_id) == CellState.LOCKED
        )
        return self._lock_result(before, locked, cell_id)

    def unlock_cell(self, cell_id: int) -> CellOperationResult:
        if not self.device.is_valid_cell(cell_id):
            return CellOperationResult(False, [], "INVALID_DATA")
        if self.has_open_cells():
            return CellOperationResult(False, [], "CELL_OPEN")
        if self.device.get_cell_state(cell_id) == CellState.UNLOCKED:
            return CellOperationResult(True, [])

        before = self.device.get_cells_states()
        unlocked = self.device.unlock_cell(cell_id)
        changes = self._reconcile_changes(before)
        success = (
            unlocked
            and self.device.get_cell_state(cell_id) == CellState.UNLOCKED
        )
        return CellOperationResult(
            success,
            changes,
            None if success else "UNLOCK_FAILED",
            None if success else cell_id,
        )

    def lock_all_cells(self) -> CellOperationResult:
        if self.has_open_cells():
            return CellOperationResult(False, [], "CELL_OPEN")
        before = self.device.get_cells_states()
        locked = self.device.lock_all_cells()
        success = locked and all(
            state == CellState.LOCKED
            for state in self.device.get_cells_states()
        )
        return self._lock_result(before, success)

    def _lock_result(
        self,
        before: list[CellState],
        success: bool,
        cell_id: int | None = None,
    ) -> CellOperationResult:
        changes = self._reconcile_changes(before)
        return CellOperationResult(
            success,
            changes,
            None if success else "LOCK_FAILED",
            None if success else cell_id,
        )

    def _reconcile_changes(
        self, before: list[CellState]
    ) -> list[tuple[int, CellState]]:
        self.reconcile_physical_states()
        return [
            (cell, state)
            for cell, (previous, state) in enumerate(
                zip(before, self.cells_states), 1
            )
            if previous != state
        ]

    def on_cell_opened(self, cell_id: int, execution: bool) -> bool:
        self.reconcile_physical_states()
        if self.device.get_cell_state(cell_id) != CellState.OPENED:
            return False
        if execution:
            if cell_id not in self.available_cells:
                return False
            self.opened_cells.add(cell_id)
            self.available_cells.remove(cell_id)
            self.available_cells.append(cell_id)
        return True

    def on_cell_closed(
        self, cell_id: int, execution: bool = False
    ) -> CellOperationResult:
        self.reconcile_physical_states()
        result = self.lock_cell(cell_id)
        if execution:
            self.restore_execution_selection()
        return result

    def restore_execution_selection(self) -> None:
        self.selected_cell_id = next(
            (
                cell
                for cell, state in enumerate(self.device.get_cells_states(), 1)
                if state != CellState.LOCKED
            ),
            None,
        )

    def has_open_cells(self) -> bool:
        return CellState.OPENED in self.device.get_cells_states()

    def get_cells_states(self) -> list[CellState]:
        return self.cells_states.copy()

    def get_selected_cell(self) -> int | None:
        return self.selected_cell_id

    def clear_selection(self) -> None:
        self.selected_cell_id = None

    def reset_access(self) -> None:
        self.clear_selection()
        self.available_cells.clear()
        self.opened_cells.clear()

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
