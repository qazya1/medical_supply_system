from datetime import datetime, timedelta, timezone
from hashlib import sha256
from sqlite3 import OperationalError

import pytest

from device.main import create_app

_TOKEN = "test-loading-session"
_PLAN = {
    "scheduleId": 15,
    "entries": [
        {"cellId": 1, "appointmentTime": "2027-01-02T08:00:00"},
        {"cellId": 2, "appointmentTime": "2027-01-02T08:00:00"},
    ],
}
_CYCLE = {"scheduleId": 15}


@pytest.fixture
def app(database_path: str):
    app = create_app(database_path, 3, "operator", "test-only")
    controller = app.extensions["device_controller"]
    controller.memory_driver.write_session_token(
        sha256(_TOKEN.encode()).hexdigest(),
        datetime.now(timezone.utc) + timedelta(days=1),
    )
    try:
        yield app
    finally:
        controller.shutdown()


def command(client, name, data=None):
    reply = client.post(
        "/api/command",
        json={
            "messageId": 12,
            "clientSessionToken": _TOKEN,
            "command": name,
            "data": data,
        },
    )
    assert reply.status_code == 200
    assert reply.json["messageId"] == 12
    return reply.json


def result(client, name, data=None):
    return command(client, name, data)["result"]


def state(client):
    return command(client, "GET_DEVICE_STATE")["data"]


def select(client, cell):
    return result(client, "SELECT_LOADING_CELL", {**_CYCLE, "cellId": cell})


def load_cell(client, cell):
    assert select(client, cell) == "SUCCESS"
    assert client.post("/simulation/button").status_code == 204
    assert client.post(f"/simulation/cells/{cell}/open").status_code == 204
    assert client.post(f"/simulation/cells/{cell}/close").status_code == 204


def test_loading_physical_actions_record_distinct_events(app):
    client = app.test_client()
    assert result(client, "SET_SCHEDULE", _PLAN) == "SUCCESS"
    assert state(client) == {
        "mode": "AWAITING_LOADING",
        "scheduleId": 15,
        "cellsStates": ["LOCKED"] * 3,
        "loadingOpenedCells": [],
        "selectedCellId": None,
        "timeSynchronized": False,
    }
    assert result(client, "START_LOADING", _CYCLE) == "SUCCESS"
    assert select(client, 3) == "INVALID_DATA"
    assert select(client, 1) == "SUCCESS"
    assert client.post("/simulation/cells/1/open").status_code == 409
    assert state(client)["cellsStates"][0] == "LOCKED"
    assert client.post("/simulation/button").status_code == 204
    assert client.post("/simulation/button").status_code == 204
    assert client.post("/simulation/cells/1/open").status_code == 204
    assert client.post("/simulation/cells/2/open").status_code == 409
    assert select(client, 2) == "CELL_OPEN"
    assert (
        result(
            client, "SET_DEVICE_TIME", {"currentTime": "2027-01-01T10:00:00"}
        )
        == "SUCCESS"
    )
    assert result(client, "COMPLETE_LOADING", _CYCLE) == "CELL_OPEN"
    assert result(client, "CANCEL_LOADING", _CYCLE) == "CELL_OPEN"
    assert client.post("/simulation/cells/1/close").status_code == 204
    assert state(client)["cellsStates"] == ["LOCKED"] * 3
    assert state(client)["loadingOpenedCells"] == [1]

    events = command(client, "GET_EVENTS", {"limit": 100})["data"]["events"]
    assert [event["eventType"] for event in events] == [
        "CELL_UNLOCKED",
        "CELL_OPENED",
        "CELL_CLOSED",
        "CELL_LOCKED",
    ]
    assert all(
        event["deviceMode"] == "LOADING" and event["scheduleId"] == 15
        for event in events
    )


def test_cancel_restart_and_resume_preserve_progress(app, database_path):
    client = app.test_client()
    assert result(client, "SET_SCHEDULE", _PLAN) == "SUCCESS"
    assert result(client, "START_LOADING", _CYCLE) == "SUCCESS"
    load_cell(client, 1)
    assert result(client, "CANCEL_LOADING", _CYCLE) == "SUCCESS"
    assert result(client, "SET_SCHEDULE", _PLAN) == "INVALID_DATA"
    assert state(client)["loadingOpenedCells"] == [1]
    app.extensions["device_controller"].shutdown()

    restored = create_app(database_path, 3)
    try:
        client = restored.test_client()
        assert state(client)["mode"] == "AWAITING_LOADING"
        assert state(client)["loadingOpenedCells"] == [1]
        assert result(client, "START_LOADING", _CYCLE) == "SUCCESS"
        assert state(client)["loadingOpenedCells"] == [1]
        assert result(client, "COMPLETE_LOADING", _CYCLE) == "INVALID_MODE"
        assert (
            result(
                client,
                "SET_DEVICE_TIME",
                {"currentTime": "2027-01-01T10:00:00"},
            )
            == "SUCCESS"
        )
        assert result(client, "COMPLETE_LOADING", _CYCLE) == "SUCCESS"
        assert state(client)["mode"] == "EXECUTION"
        assert state(client)["loadingOpenedCells"] is None
        assert client.post("/simulation/button").status_code == 204
        assert client.post("/simulation/cells/1/open").status_code == 409
        assert result(client, "FINISH_SCHEDULE", _CYCLE) == "SUCCESS"
        assert state(client)["mode"] == "IDLE"
        assert state(client)["scheduleId"] is None
        assert (
            len(
                command(client, "GET_EVENTS", {"limit": 100})["data"]["events"]
            )
            == 4
        )
    finally:
        restored.extensions["device_controller"].shutdown()


def test_write_failure_reports_error_and_keeps_real_lock_state(
    app, monkeypatch
):
    client = app.test_client()
    controller = app.extensions["device_controller"]
    assert result(client, "SET_SCHEDULE", _PLAN) == "SUCCESS"
    assert result(client, "START_LOADING", _CYCLE) == "SUCCESS"
    assert select(client, 1) == "SUCCESS"
    assert client.post("/simulation/button").status_code == 204

    original = controller.memory_driver.write_runtime_state

    def fail_once(snapshot):
        monkeypatch.setattr(
            controller.memory_driver, "write_runtime_state", original
        )
        raise OperationalError("test write error")

    monkeypatch.setattr(
        controller.memory_driver, "write_runtime_state", fail_once
    )
    assert select(client, 2) == "ERROR"
    observed = state(client)
    assert observed["selectedCellId"] == 1
    assert observed["cellsStates"] == ["LOCKED"] * 3
    assert (
        controller.memory_driver.read_runtime_state()
        .physical_cell_states[0]
        .value
        == "LOCKED"
    )
    events = command(client, "GET_EVENTS", {"limit": 100})["data"]["events"]
    assert [item["eventType"] for item in events] == [
        "CELL_UNLOCKED",
        "CELL_LOCKED",
        "DEVICE_ERROR",
    ]


def test_simulation_accepts_only_its_own_loopback_origin(app):
    client = app.test_client()
    assert client.get("/simulation").status_code == 200
    assert (
        client.post(
            "/simulation/button", headers={"Origin": "http://localhost"}
        ).status_code
        == 204
    )
    assert (
        client.post(
            "/simulation/button", headers={"Origin": "http://other.example"}
        ).status_code
        == 403
    )
    assert (
        client.get(
            "/simulation/state", base_url="http://other.example"
        ).status_code
        == 403
    )
    assert (
        client.get(
            "/simulation/state", environ_overrides={"REMOTE_ADDR": "192.0.2.1"}
        ).status_code
        == 403
    )
