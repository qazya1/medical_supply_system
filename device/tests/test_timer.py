from datetime import datetime, timedelta
from sqlite3 import OperationalError
from threading import Event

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


def test_loading_reminder_only_once_across_cancel(controller):
    controller.device_timer.set_time(_TIME)
    controller.on_timer_tick()
    assert not events(controller)
    install(controller)
    controller.on_timer_tick()
    assert controller.start_loading(5) == CommandAnswerCode.SUCCESS
    controller.on_timer_tick()
    assert controller.cancel_loading(5) == CommandAnswerCode.SUCCESS
    controller.on_timer_tick()
    event, = events(controller)
    assert event.event_type == DeviceEventType.LOADING_REQUIRED
    assert event.data is None
    assert event.device_mode == DeviceState.AWAITING_LOADING
    assert controller.cells_controller.available_cells == []


def test_restart_adds_newly_due_portion_without_repeating_events(
    controller, database_path, monkeypatch,
):
    wall = datetime(2032, 1, 2, 6)

    class TestWallClock(datetime):
        @classmethod
        def now(cls):
            return wall

    monkeypatch.setattr(device_timer, "datetime", TestWallClock)
    install(controller)
    execute(controller, _TIME)
    controller.on_timer_tick()
    previous_ids = [item.event_id for item in events(controller)]
    controller.shutdown()

    wall += timedelta(minutes=6)
    restarted = create_app(database_path, 3).extensions["device_controller"]
    try:
        restarted.on_timer_tick()
        assert restarted.cells_controller.available_cells == [2, 1, 3]
        journal = events(restarted)
        assert [item.event_id for item in journal[:2]] == previous_ids
        assert journal[2].data == {"cellId": 3}
        restarted.on_timer_tick()
        assert events(restarted) == journal
    finally:
        restarted.shutdown()


def test_failed_tick_rolls_back_notifications_and_signal(controller, monkeypatch):
    install(controller)
    execute(controller, _TIME)
    original = controller.event_journal.register_event
    signals = []
    monkeypatch.setattr(controller.device, "signal_intake_due", lambda: signals.append(True))

    def fail_second(event):
        if event.data == {"cellId": 1}:
            raise OperationalError("test storage error")
        return original(event)

    monkeypatch.setattr(controller.event_journal, "register_event", fail_second)
    controller.on_timer_tick()
    assert controller.cells_controller.available_cells == []
    assert controller.notified_cells == set()
    assert controller.memory_driver.read_runtime_state().available_cells == []
    assert not signals
    assert [item.event_type for item in events(controller)] == [DeviceEventType.DEVICE_ERROR]

    monkeypatch.setattr(controller.event_journal, "register_event", original)
    controller.on_timer_tick()
    assert controller.cells_controller.available_cells == [2, 1]
    assert signals == [True]
    assert [item.event_type for item in events(controller)] == [
        DeviceEventType.DEVICE_ERROR, DeviceEventType.INTAKE_DUE, DeviceEventType.INTAKE_DUE,
    ]


def test_background_tick_without_client_and_events_after_restart(controller, database_path, monkeypatch):
    install(controller)
    execute(controller, _TIME)
    signaled = Event()
    signal = controller.device.signal_intake_due

    def signal_and_notify():
        signal()
        signaled.set()

    monkeypatch.setattr(controller.device, "signal_intake_due", signal_and_notify)
    controller.device_timer.start()
    try:
        assert signaled.wait(3)
        assert controller.device.see_intake_signal()
    finally:
        controller.shutdown()

    app = create_app(database_path, 3)
    current = app.extensions["device_controller"]
    try:
        assert current.cells_controller.available_cells == [2, 1]
        token, _ = current.users_manager._create_session_token()
        client = app.test_client()
        assert client.get("/simulation/state").json["cellsStates"] == ["LOCKED"] * 3
        reply = client.post("/api/command", json={
            "messageId": 1, "command": "GET_EVENTS", "clientSessionToken": token,
            "data": {"limit": 100},
        })
        assert [item["eventType"] for item in reply.json["data"]["events"]] == ["INTAKE_DUE"] * 2
    finally:
        current.shutdown()
