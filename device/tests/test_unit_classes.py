"""Изолированные проверки классов устройства без HTTP, SQLite и таймера."""

from unittest.mock import Mock

from device.commands.executors import FinishScheduleCommandExecutor
from device.controllers.cells_controller import CellsController
from device.models.contracts import ClientMessage, CommandAnswerCode, CommandType
from device.physical.physical_device import PhysicalDevice


def test_add_available_cell_rejects_duplicates_and_invalid_ids():
    """T-11. UC-04 / SYS-01. Проверка добавления доступной ячейки.

    Подготовить контроллер с тремя ячейками и добавить допустимые номера.
    Повторный, нулевой и превышающий вместимость номера отклоняются.
    Очередь сохраняет порядок первого добавления без дубликатов.
    """
    cells = CellsController(PhysicalDevice(3))

    assert cells.add_available_cell(2)
    assert cells.add_available_cell(1)
    assert not cells.add_available_cell(2)
    assert not cells.add_available_cell(0)
    assert not cells.add_available_cell(4)

    assert cells.available_cells == [2, 1]


def test_finish_schedule_executor_delegates_and_returns_result():
    """T-12. CMD / UC-03. Делегирование команды завершения.

    Подменить получателя команды и вернуть предметный отказ.
    Исполнитель должен передать ID расписания ровно один раз,
    сохранить ID сообщения и вернуть код получателя без изменения.
    """
    device = Mock(spec=["finish_schedule"])
    device.finish_schedule.return_value = CommandAnswerCode.INVALID_MODE
    executor = FinishScheduleCommandExecutor(device)
    message = ClientMessage(42, "test-token", CommandType.FINISH_SCHEDULE,
                            {"scheduleId": 17})

    answer = executor.execute(message)

    device.finish_schedule.assert_called_once_with(17)
    assert answer.message_id == 42
    assert answer.result == CommandAnswerCode.INVALID_MODE
    assert answer.data is None
