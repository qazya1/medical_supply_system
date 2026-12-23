from datetime import datetime, timedelta, timezone
from hashlib import sha256
from sqlite3 import OperationalError

import pytest

from device.main import create_app
from device.models.contracts import DeviceEventType, DeviceState, Schedule

_TOKEN = "test-events-session"


def command(client, name, data):
    response = client.post(
        "/api/command",
        json={
            "messageId": 15,
            "command": name,
            "clientSessionToken": _TOKEN,
            "data": data,
        },
    )
    assert response.status_code == 200
    return response.json


def start_device(database_path):
    app = create_app(database_path, 3, "operator", "test-factory")
    controller = app.extensions["device_controller"]
    return app, controller


def set_session(controller):
    controller.memory_driver.write_session_token(
        sha256(_TOKEN.encode()).hexdigest(),
        datetime.now(timezone.utc) + timedelta(days=1),
    )


def event_ids(reply):
    return [event["eventId"] for event in reply["data"]["events"]]


def test_journal_survives_restart_and_http_ack_is_selective(database_path):
    _, controller = start_device(database_path)
    try:
        set_session(controller)
        controller.device_timer.set_time(datetime(2027, 1, 2, 8))
        first = controller.make_event(
            DeviceEventType.DEVICE_ERROR,
            {"errorCode": "LOCK_FAILED", "cellId": None},
        )
        second = controller.make_event(
            DeviceEventType.DEVICE_ERROR,
            {"errorCode": "STORAGE_ERROR", "cellId": None},
        )
        first_id = controller.event_journal.register_event(first)
        second_id = controller.event_journal.register_event(second)
        assert 0 < first_id < second_id
    finally:
        controller.shutdown()

    app, controller = start_device(database_path)
    try:
        client = app.test_client()
        first_get = command(client, "GET_EVENTS", {"limit": 1})
        assert first_get["data"]["events"] == [
            {
                "eventId": first_id,
                "eventType": "DEVICE_ERROR",
                "deviceMode": "IDLE",
                "scheduleId": None,
                "occurredAt": first.occurred_at.isoformat(timespec="seconds"),
                "data": first.data,
            }
        ]
        both = command(client, "GET_EVENTS", {"limit": 100})
        assert event_ids(both) == [first_id, second_id]
        assert command(client, "GET_EVENTS", {"limit": 100}) == both

        for ids in ([second_id, second_id], [second_id], []):
            assert command(
                client, "ACKNOWLEDGE_EVENTS", {"eventIds": ids}
            ) == {
                "messageId": 15,
                "result": "SUCCESS",
                "data": None,
            }
        assert event_ids(command(client, "GET_EVENTS", {"limit": 100})) == [
            first_id
        ]
        third_id = controller.event_journal.register_event(second)
        assert third_id > second_id
    finally:
        controller.shutdown()


def test_event_keeps_context_and_data_at_creation(database_path):
    _, controller = start_device(database_path)
    try:
        controller.schedule_manager.schedule = Schedule(7, [])
        controller.state = DeviceState.EXECUTION
        data = {"cellId": 1}
        event = controller.make_event(DeviceEventType.CELL_OPENED, data)
        data["cellId"] = 2
        controller.schedule_manager.schedule = Schedule(8, [])
        controller.state = DeviceState.LOADING
        controller.event_journal.register_event(event)

        (stored,) = controller.event_journal.get_pending_events(1)
        assert stored.schedule_id == 7
        assert stored.device_mode == DeviceState.EXECUTION
        assert stored.occurred_at == event.occurred_at
        assert stored.data == {"cellId": 1}
    finally:
        controller.shutdown()


def test_event_error_rolls_back_snapshot_and_other_events(
    database_path, monkeypatch
):
    _, controller = start_device(database_path)
    try:
        memory = controller.memory_driver
        previous = memory.read_runtime_state()
        controller.device_timer.set_time(datetime(2027, 1, 2, 9))
        events = [
            controller.make_event(
                DeviceEventType.DEVICE_ERROR,
                {"errorCode": name, "cellId": None},
            )
            for name in ("LOCK_FAILED", "STORAGE_ERROR")
        ]
        original = memory.append_event

        def append(event):
            if event is events[1]:
                raise OperationalError("test write error")
            return original(event)

        monkeypatch.setattr(memory, "append_event", append)
        with pytest.raises(OperationalError):
            controller.save_runtime_state(events)

        assert memory.read_runtime_state() == previous
        assert memory.read_pending_events(100) == []

        controller.save_runtime_state(events[:1])
        assert memory.read_runtime_state().clock_offset is not None
        assert len(memory.read_pending_events(100)) == 1
    finally:
        controller.shutdown()


def test_acknowledgement_error_rolls_back_removal(database_path, monkeypatch):
    app, controller = start_device(database_path)
    try:
        set_session(controller)
        memory = controller.memory_driver
        event = controller.make_event(
            DeviceEventType.DEVICE_ERROR,
            {"errorCode": "STORAGE_ERROR", "cellId": None},
        )
        first = memory.append_event(event)
        second = memory.append_event(event)
        original = memory.acknowledge_event

        def delete(event_id):
            if event_id == second:
                raise OperationalError("test ACK error")
            original(event_id)

        monkeypatch.setattr(memory, "acknowledge_event", delete)
        client = app.test_client()
        assert (
            command(
                client, "ACKNOWLEDGE_EVENTS", {"eventIds": [first, second]}
            )["result"]
            == "ERROR"
        )
        assert event_ids(command(client, "GET_EVENTS", {"limit": 100})) == [
            first,
            second,
        ]
    finally:
        controller.shutdown()
