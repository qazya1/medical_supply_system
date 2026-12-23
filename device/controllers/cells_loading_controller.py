from __future__ import annotations


class CellsLoadingController:
    def __init__(self, cell_count: int) -> None:
        self.cells_was_opened = [False] * cell_count

    def cell_open_register(self, cell_id: int) -> None:
        raise NotImplementedError

    def get_cells_opened_info(self) -> list[int]:
        raise NotImplementedError

    def restore_opened_cells(self, cell_ids: list[int]) -> None:
        raise NotImplementedError
