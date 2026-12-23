from device.models.contracts import CellState


class PhysicalDevice:
    def __init__(self, cell_count: int) -> None:
        self.cells_real_states = [CellState.LOCKED] * cell_count

    def flashing_allow_led(self) -> None:
        raise NotImplementedError

    def flashing_disable_led(self) -> None:
        raise NotImplementedError

    def signal_intake_due(self) -> None:
        raise NotImplementedError

    def see_allow_led_state(self) -> bool:
        raise NotImplementedError

    def see_disable_led_state(self) -> bool:
        raise NotImplementedError

    def unlock_cell(self, cell_id: int) -> bool:
        raise NotImplementedError

    def lock_cell(self, cell_id: int) -> bool:
        raise NotImplementedError

    def lock_all_cells(self) -> bool:
        raise NotImplementedError

    def get_cell_state(self, cell_id: int) -> CellState:
        raise NotImplementedError

    def get_cells_states(self) -> list[CellState]:
        return self.cells_real_states.copy()

    def get_cell_count(self) -> int:
        return len(self.cells_real_states)

    def simulate_cell_opening(self, cell_id: int) -> bool:
        raise NotImplementedError

    def simulate_cell_closing(self, cell_id: int) -> bool:
        raise NotImplementedError

    def restore_cell_states(self, states: list[CellState]) -> None:
        if len(states) != self.get_cell_count():
            raise ValueError("Stored cell count differs from configuration.")
        self.cells_real_states = states.copy()
