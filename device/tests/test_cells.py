from datetime import datetime, timedelta
from sqlite3 import OperationalError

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


def test_switch_stops_on_failed_lock_and_journals_partial_success(execution, monkeypatch):
    controller, client, _ = execution
    cells = controller.cells_controller
    make_due(controller)
    assert client.post("/simulation/button").status_code == 204
    attempts = []

    def fail_unlock(cell):
        attempts.append(cell)
        return False

    monkeypatch.setattr(controller.device, "unlock_cell", fail_unlock)
    with monkeypatch.context() as patch:
        patch.setattr(controller.device, "lock_cell", lambda cell: False)
        assert client.post("/simulation/button").status_code == 409
        assert pending(controller)[-1].data == {"errorCode": "LOCK_FAILED", "cellId": 1}
        assert cells.selected_cell_id == 1
        assert attempts == []
    assert client.post("/simulation/button").status_code == 409
    assert attempts == [2]
    assert cells.selected_cell_id is None
    assert cells.available_cells == [1, 2]
    assert controller.memory_driver.read_runtime_state().physical_cell_states == [
        CellState.LOCKED
    ] * 3
    locked, error = pending(controller)[-2:]
    assert (locked.event_type, locked.data) == (DeviceEventType.CELL_LOCKED, {"cellId": 1})
    assert (error.event_type, error.data) == (
        DeviceEventType.DEVICE_ERROR, {"errorCode": "UNLOCK_FAILED", "cellId": 2},
    )


@pytest.mark.parametrize("clock_reversed", [False, True])
@pytest.mark.parametrize("open_on_restart", [False, True])
def test_restores_selection_and_checks_clock_before_first_tick(
    execution, database_path, clock_reversed, open_on_restart,
):
    controller, client, wall = execution
    make_due(controller)
    assert client.post("/simulation/button").status_code == 204
    if open_on_restart:
        assert client.post("/simulation/cells/1/open").status_code == 204
    controller.shutdown()

    if clock_reversed:
        wall.current -= timedelta(minutes=1)
    app = create_app(database_path, 3, "operator", "test-only")
    restarted = app.extensions["device_controller"]
    client = app.test_client()
    try:
        assert restarted.cells_controller.selected_cell_id == 1
        assert restarted.cells_controller.available_cells == (
            [2, 1] if open_on_restart else [1, 2]
        )
        assert restarted.cells_controller.opened_cells == ({1} if open_on_restart else set())
        if not open_on_restart:
            assert client.post("/simulation/cells/1/open").status_code == (
                409 if clock_reversed else 204
            )
        if open_on_restart or not clock_reversed:
            assert client.post("/simulation/cells/1/close").status_code == 204
            assert restarted.cells_controller.selected_cell_id is None
        assert client.post("/simulation/button").status_code == 204
        expected_state = "LOCKED" if clock_reversed else "UNLOCKED"
        assert client.get("/simulation/state").json["cellsStates"][1] == expected_state
        assert client.post("/simulation/cells/2/open").status_code == (
            409 if clock_reversed else 204
        )
        assert any(
            event.data == {"errorCode": "STATE_MISMATCH", "cellId": None}
            for event in pending(restarted)
        ) == clock_reversed
    finally:
        restarted.shutdown()


def test_storage_retry_preserves_opening_and_queue(execution, monkeypatch):
    controller, client, _ = execution
    make_due(controller)
    assert client.post("/simulation/button").status_code == 204
    original = controller.memory_driver.write_runtime_state

    def fail_once(snapshot):
        monkeypatch.setattr(controller.memory_driver, "write_runtime_state", original)
        raise OperationalError("test storage error")

    monkeypatch.setattr(controller.memory_driver, "write_runtime_state", fail_once)
    assert client.post("/simulation/cells/1/open").status_code == 409
    snapshot = controller.memory_driver.read_runtime_state()
    assert snapshot.physical_cell_states[0] == CellState.OPENED
    assert snapshot.available_cells == [2, 1]
    assert snapshot.opened_cells == [1]
    opened, error = pending(controller)[-2:]
    assert opened.event_type == DeviceEventType.CELL_OPENED
    assert error.data == {"errorCode": "STORAGE_ERROR", "cellId": None}
    assert client.post("/simulation/cells/1/close").status_code == 204


def test_persistent_storage_failure_preserves_safe_close(execution, monkeypatch):
    controller, client, _ = execution
    make_due(controller)
    assert client.post("/simulation/button").status_code == 204

    def fail_write(snapshot):
        raise OperationalError("test storage error")

    monkeypatch.setattr(controller.memory_driver, "write_runtime_state", fail_write)
    assert client.post("/simulation/cells/1/open").status_code == 409
    assert controller.device.get_cell_state(1) == CellState.OPENED
    assert pending(controller)[-1].data == {"errorCode": "STORAGE_ERROR", "cellId": None}
    assert client.post("/simulation/cells/1/close").status_code == 409
    assert controller.device.get_cell_state(1) == CellState.LOCKED
    assert client.post("/simulation/button").status_code == 204
    assert client.get("/simulation/state").json["cellsStates"] == ["LOCKED"] * 3
