from time import monotonic

from device.models.contracts import CellState


class PhysicalDevice:
    def __init__(self, cell_count: int) -> None:
        self.cells_real_states = [CellState.LOCKED] * cell_count
        self._allow_until = 0.0
        self._deny_until = 0.0
        self._intake_until = 0.0

    def flashing_allow_led(self) -> None:
        self._allow_until = monotonic() + 1
        self._deny_until = 0.0

    def flashing_disable_led(self) -> None:
        self._deny_until = monotonic() + 1
        self._allow_until = 0.0

    def signal_intake_due(self) -> None:
        self._intake_until = monotonic() + 2

    def see_allow_led_state(self) -> bool:
        return monotonic() < self._allow_until

    def see_disable_led_state(self) -> bool:
        return monotonic() < self._deny_until

    def see_intake_signal(self) -> bool:
        return monotonic() < self._intake_until

    def is_valid_cell(self, cell_id: int) -> bool:
        return type(cell_id) is int and 1 <= cell_id <= self.get_cell_count()

    def unlock_cell(self, cell_id: int) -> bool:
        if not self.is_valid_cell(cell_id) or any(
            index != cell_id and state != CellState.LOCKED
            for index, state in enumerate(self.cells_real_states, 1)
        ):
            return False
        return self._move(cell_id, CellState.LOCKED, CellState.UNLOCKED)

    def lock_cell(self, cell_id: int) -> bool:
        return self._move(cell_id, CellState.UNLOCKED, CellState.LOCKED)

    def lock_all_cells(self) -> bool:
        if CellState.OPENED in self.cells_real_states:
            return False
        for cell, state in enumerate(self.cells_real_states, 1):
            if state == CellState.UNLOCKED and not self.lock_cell(cell):
                return False
        return True

    def get_cell_state(self, cell_id: int) -> CellState:
        if not self.is_valid_cell(cell_id):
            raise ValueError("Invalid cell ID.")
        return self.cells_real_states[cell_id - 1]

    def get_cells_states(self) -> list[CellState]:
        return self.cells_real_states.copy()

    def get_cell_count(self) -> int:
        return len(self.cells_real_states)

    def simulate_cell_opening(self, cell_id: int) -> bool:
        return self._move(cell_id, CellState.UNLOCKED, CellState.OPENED)

    def simulate_cell_closing(self, cell_id: int) -> bool:
        return self._move(cell_id, CellState.OPENED, CellState.UNLOCKED)

    def restore_cell_states(self, states: list[CellState]) -> None:
        if (
            len(states) != self.get_cell_count()
            or sum(state != CellState.LOCKED for state in states) > 1
        ):
            raise ValueError("Invalid stored physical cell states.")
        self.cells_real_states = states.copy()

    def _move(
        self, cell_id: int, expected: CellState, target: CellState
    ) -> bool:
        if (
            not self.is_valid_cell(cell_id)
            or self.get_cell_state(cell_id) != expected
        ):
            return False
        self.cells_real_states[cell_id - 1] = target
        return self.get_cell_state(cell_id) == target
