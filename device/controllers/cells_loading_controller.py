from __future__ import annotations


class CellsLoadingController:
    def __init__(self, cell_count: int) -> None:
        self.cells_was_opened = [False] * cell_count

    def cell_open_register(self, cell_id: int) -> None:
        if not 1 <= cell_id <= len(self.cells_was_opened):
            raise ValueError("Invalid loading cell ID.")
        self.cells_was_opened[cell_id - 1] = True

    def get_cells_opened_info(self) -> list[int]:
        return [
            cell
            for cell, opened in enumerate(self.cells_was_opened, 1)
            if opened
        ]

    def restore_opened_cells(self, cell_ids: list[int]) -> None:
        opened = set(cell_ids)
        self.cells_was_opened = [
            cell in opened for cell in range(1, len(self.cells_was_opened) + 1)
        ]
