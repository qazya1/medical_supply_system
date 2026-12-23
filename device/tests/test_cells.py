from datetime import datetime, timedelta

import pytest

from device.controllers import device_timer
from device.main import create_app
from device.models.contracts import (
    CellState,
    CommandAnswerCode,
    DeviceEventType,
    DeviceState,
    Schedule,
    ScheduleEntry,
)

_TIME = datetime(2032, 1, 2, 8)


@pytest.fixture
def execution(database_path, monkeypatch):
    class WallClock(datetime):
        current = _TIME - timedelta(hours=2)

        @classmethod
        def now(cls):
            return cls.current

    monkeypatch.setattr(device_timer, "datetime", WallClock)
    app = create_app(database_path, 3, "operator", "test-only")
    controller = app.extensions["device_controller"]
    try:
        schedule = Schedule(5, [
            ScheduleEntry(_TIME, 1),
            ScheduleEntry(_TIME, 2),
            ScheduleEntry(_TIME + timedelta(minutes=5), 3),
        ])
        assert controller.install_schedule(schedule) == CommandAnswerCode.SUCCESS
        assert controller.start_loading(5) == CommandAnswerCode.SUCCESS
        early = _TIME - timedelta(minutes=1)
        assert controller.set_device_time(early) == CommandAnswerCode.SUCCESS
        assert controller.complete_loading(5) == CommandAnswerCode.SUCCESS
        yield controller, app.test_client(), WallClock
    finally:
        controller.shutdown()


def pending(controller):
    return controller.event_journal.get_pending_events(100)


def make_due(controller, time=_TIME):
    controller.device_timer.set_time(time)
    controller.on_timer_tick()


def test_cycles_then_rotates_queue_on_actual_opening(execution):
    """T-08. UC-04. Циклический доступ к наступившим порциям.

    Предусловия:
        Устройство в EXECUTION с управляемыми часами. Две порции назначены
        на один срок, третья позже. Действия выполняются через симулятор.

    Действия:
        Попробовать открыть ячейку досрочно. Довести часы до срока и пройти
        первые две ячейки по кругу. Открыть вторую крышку, попробовать
        переключиться и дождаться третьей порции. Закрыть крышку, повторно
        открыть вторую ячейку и затем открыть первую.

    Ожидаемый результат:
        Досрочное открытие отклоняется. Кнопка меняет выбор по кругу, сохраняя
        порядок очереди. При открытой крышке переключение запрещено, новая
        порция встаёт перед открывавшейся. Закрытие блокирует ячейку и
        сбрасывает выбор, повторный доступ сохраняется, фактическое открытие
        переносит ячейку в хвост. Журнал отражает порядок операций замков
        и контекст открытия и закрытия.
    """
    controller, client, _ = execution
    cells = controller.cells_controller
    assert client.get("/simulation").status_code == 200
    assert client.post("/simulation/button").status_code == 204
    assert client.get("/simulation/state").json["denyLed"]
    assert client.post("/simulation/cells/1/open").status_code == 409
    assert pending(controller) == []

    make_due(controller)
    for selected in (1, 2, 1, 2):
        assert client.post("/simulation/button").status_code == 204
        assert cells.selected_cell_id == selected
        assert cells.available_cells == [1, 2]
    state = client.get("/simulation/state").json
    assert state["cellsStates"] == ["LOCKED", "UNLOCKED", "LOCKED"]
    assert state["allowLed"]
    assert [(event.event_type, event.data["cellId"])
            for event in pending(controller)[2:5]] == [
        (DeviceEventType.CELL_UNLOCKED, 1),
        (DeviceEventType.CELL_LOCKED, 1),
        (DeviceEventType.CELL_UNLOCKED, 2),
    ]

    assert client.post("/simulation/cells/2/open").status_code == 204
    assert cells.available_cells == [1, 2]
    assert cells.opened_cells == {2}
    history = pending(controller)
    assert client.post("/simulation/button").status_code == 204
    assert client.get("/simulation/state").json["denyLed"]
    assert pending(controller) == history
    make_due(controller, _TIME + timedelta(minutes=5))
    assert cells.available_cells == [1, 3, 2]
    assert cells.selected_cell_id == 2
    assert client.get("/simulation/state").json["cellsStates"][1] == "OPENED"

    assert client.post("/simulation/cells/2/close").status_code == 204
    assert cells.selected_cell_id is None
    assert controller.device.get_cells_states() == [CellState.LOCKED] * 3
    for selected in (1, 3, 2):
        assert client.post("/simulation/button").status_code == 204
        assert cells.selected_cell_id == selected
    assert client.post("/simulation/cells/2/open").status_code == 204
    assert client.post("/simulation/cells/2/close").status_code == 204
    assert client.post("/simulation/button").status_code == 204
    assert client.post("/simulation/cells/1/open").status_code == 204
    assert cells.available_cells == [3, 2, 1]
    assert cells.opened_cells == {1, 2}
    actual = [event for event in pending(controller) if event.event_type in (
        DeviceEventType.CELL_OPENED, DeviceEventType.CELL_CLOSED,
    )]
    assert [event.data["cellId"] for event in actual] == [2, 2, 2, 2, 1]
    assert all(event.schedule_id == 5 and event.device_mode == DeviceState.EXECUTION
               and event.occurred_at >= _TIME for event in actual)
    history = pending(controller)
    for index, event in enumerate(history):
        if event.event_type == DeviceEventType.CELL_CLOSED:
            locked = history[index + 1]
            assert locked.event_type == DeviceEventType.CELL_LOCKED
            assert locked.data == event.data
