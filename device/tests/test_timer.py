from datetime import datetime, timedelta

import pytest

from device.main import create_app
from device.models.contracts import (
    CellState,
    CommandAnswerCode,
    DeviceState,
    Schedule,
    ScheduleEntry,
)

_TIME = datetime(2032, 1, 2, 8)


@pytest.fixture
def controller(database_path):
    app = create_app(database_path, 3, "operator", "test-only")
    current = app.extensions["device_controller"]
    try:
        yield current
    finally:
        current.shutdown()


def install(controller):
    schedule = Schedule(5, [
        ScheduleEntry(_TIME, 2),
        ScheduleEntry(_TIME, 1),
        ScheduleEntry(_TIME + timedelta(minutes=5), 3),
    ])
    assert controller.install_schedule(schedule) == CommandAnswerCode.SUCCESS


def execute(controller, time):
    assert controller.start_loading(5) == CommandAnswerCode.SUCCESS
    assert controller.set_device_time(time) == CommandAnswerCode.SUCCESS
    assert controller.complete_loading(5) == CommandAnswerCode.SUCCESS


def events(controller):
    return controller.event_journal.get_pending_events(100)


def test_timing_order_and_duplicate_suppression(controller, monkeypatch):
    """T-07. SYS-01. Наступление порций и подавление повторов.

    В EXECUTION две порции назначены на одно время, третья позже. Вызвать
    тик до срока, дважды в первый срок, затем отметить одну ячейку
    открывавшейся, установить выбор и довести часы до третьей порции.
    До срока очередь и журнал пусты. Совпадающие порции идут в порядке
    расписания с одним сигналом. Новая порция встаёт перед открывавшейся,
    выбор и режим сохраняются, все замки закрыты.
    """
    install(controller)
    execute(controller, _TIME - timedelta(minutes=1))
    signals = []
    monkeypatch.setattr(controller.device, "signal_intake_due", lambda: signals.append(True))
    controller.on_timer_tick()
    assert controller.cells_controller.available_cells == []
    assert events(controller) == []

    controller.device_timer.set_time(_TIME)
    controller.on_timer_tick()
    controller.on_timer_tick()
    assert controller.cells_controller.available_cells == [2, 1]
    assert [item.data for item in events(controller)] == [{"cellId": 2}, {"cellId": 1}]
    assert controller.notified_cells == {1, 2}
    assert signals == [True]

    controller.cells_controller.opened_cells.add(1)
    controller.cells_controller.selected_cell_id = 1
    controller.device_timer.set_time(_TIME + timedelta(minutes=5))
    controller.on_timer_tick()
    assert controller.cells_controller.available_cells == [2, 3, 1]
    assert controller.cells_controller.selected_cell_id == 1
    assert controller.device.get_cells_states() == [CellState.LOCKED] * 3
    assert controller.state == DeviceState.EXECUTION
    assert events(controller)[-1].data == {"cellId": 3}
