from concurrent.futures import ThreadPoolExecutor
from datetime import datetime, timedelta, timezone
from hashlib import sha256
from threading import Event

import pytest

from device.commands.base import DeviceCommandExecutor
from device.main import create_app
from device.models.contracts import (
    ClientAnswer,
    ClientMessage,
    CommandAnswerCode,
    CommandType,
    DeviceState,
)

_TEST_TOKEN = "test-session"


@pytest.fixture
def app(database_path: str):
    application = create_app(database_path, 3, "factory", "test-password")
    controller = application.extensions["device_controller"]
    controller.memory_driver.write_session_token(
        sha256(_TEST_TOKEN.encode()).hexdigest(),
        datetime.now(timezone.utc) + timedelta(days=1),
    )
    try:
        yield application
    finally:
        controller.shutdown()


def post_command(
    app, command: str, data=None, token: str | None = _TEST_TOKEN
):
    return app.test_client().post(
        "/api/command",
        json={
            "messageId": 15,
            "command": command,
            "data": data,
            "clientSessionToken": token,
        },
    )


@pytest.mark.parametrize("message_id", [True, 0, 1.0, "1", 1 << 63])
def test_bad_message_id_is_http_error(app, message_id) -> None:
    response = app.test_client().post(
        "/api/command",
        json={
            "messageId": message_id,
            "command": "GET_DEVICE_STATE",
        },
    )
    assert response.status_code == 400


def test_transport_errors_and_invalid_command_data(app) -> None:
    client = app.test_client()
    assert client.post("/api/command", data="{}").status_code == 415
    assert (
        client.post(
            "/api/command", data="{", content_type="application/json"
        ).status_code
        == 400
    )
    for command, data in (
        ("UNKNOWN", None),
        ("GET_DEVICE_STATE", []),
        ("FINISH_SCHEDULE", {"scheduleId": True}),
        ("GET_EVENTS", {"limit": False}),
    ):
        response = post_command(app, command, data)
        assert response.status_code == 200
        assert response.json == {
            "messageId": 15,
            "result": "INVALID_DATA",
            "data": None,
        }


def test_session_and_public_commands(app) -> None:
    for token in (None, "bad-token"):
        assert (
            post_command(app, "GET_DEVICE_STATE", token=token).json["result"]
            == "INVALID_TOKEN"
        )

    # A recognized but unfinished command reaches its real executor.
    assert post_command(app, "GET_DEVICE_STATE").json["result"] == "ERROR"
    login = post_command(
        app, "LOGIN", {"login": "factory", "password": "test"}, None
    )
    assert login.json["result"] == "INVALID_CREDENTIALS"
    data = {"temporaryToken": "temporary", "newPassword": "test-password"}
    assert (
        post_command(app, "CHANGE_PASSWORD", data, None).json["result"]
        == "INVALID_TOKEN"
    )

    controller = app.extensions["device_controller"]
    for expiration in (
        datetime.now(timezone.utc) - timedelta(days=1),
        datetime(2099, 1, 1),
    ):
        controller.memory_driver.write_session_token(
            sha256(_TEST_TOKEN.encode()).hexdigest(), expiration
        )
        assert (
            post_command(app, "GET_DEVICE_STATE").json["result"]
            == "INVALID_TOKEN"
        )


def test_dispatch_creates_new_executor_and_rejects_wrong_mode(app) -> None:
    controller = app.extensions["device_controller"]
    executed = []

    class Executor(DeviceCommandExecutor):
        def execute(self, message: ClientMessage) -> ClientAnswer:
            assert controller.current_command is self
            assert message == ClientMessage(
                15, _TEST_TOKEN, CommandType.GET_DEVICE_STATE, None
            )
            executed.append(self)
            return ClientAnswer(message.message_id, CommandAnswerCode.SUCCESS)

    controller.command_executor_factories[
        CommandType.GET_DEVICE_STATE, DeviceState.IDLE
    ] = Executor

    for _ in range(2):
        response = post_command(app, "GET_DEVICE_STATE")
        assert response.json == {
            "messageId": 15,
            "result": "SUCCESS",
            "data": None,
        }
        assert controller.current_command is None

    assert executed[0] is not executed[1]
    result = post_command(app, "START_LOADING", {"scheduleId": 1})
    assert result.json["result"] == "INVALID_MODE"


def test_execution_and_factory_errors_release_reservation(app) -> None:
    controller = app.extensions["device_controller"]
    key = CommandType.GET_DEVICE_STATE, DeviceState.IDLE
    original = controller.command_executor_factories[key]

    def fail():
        raise RuntimeError("test error")

    class FailingExecutor(DeviceCommandExecutor):
        def execute(self, message: ClientMessage) -> ClientAnswer:
            fail()

    for factory in (fail, FailingExecutor):
        controller.command_executor_factories[key] = factory
        assert post_command(app, "GET_DEVICE_STATE").status_code == 500
        assert controller.current_command is None

    controller.command_executor_factories[key] = original
    assert post_command(app, "GET_DEVICE_STATE").json["result"] == "ERROR"


def test_password_executor_reserves_command_without_holding_lock(app) -> None:
    controller = app.extensions["device_controller"]
    entered, finish = Event(), Event()

    class WaitingExecutor(DeviceCommandExecutor):
        def execute(self, message: ClientMessage) -> ClientAnswer:
            entered.set()
            assert finish.wait(3)
            return ClientAnswer(message.message_id, CommandAnswerCode.ERROR)

    controller.command_executor_factories[
        CommandType.CHANGE_PASSWORD, DeviceState.IDLE
    ] = WaitingExecutor
    with ThreadPoolExecutor(max_workers=1) as pool:
        future = pool.submit(
            post_command,
            app,
            "CHANGE_PASSWORD",
            {"temporaryToken": "test", "newPassword": "test-password"},
            None,
        )
        try:
            assert entered.wait(2)
            assert controller.state_lock.acquire(timeout=0.5)
            controller.state_lock.release()
            assert (
                post_command(app, "GET_DEVICE_STATE").json["result"] == "BUSY"
            )
        finally:
            finish.set()
        assert future.result(timeout=2).json["result"] == "ERROR"

    assert controller.current_command is None


def test_registered_modes_match_protocol(app) -> None:
    controller = app.extensions["device_controller"]
    all_modes = set(DeviceState)
    awaiting = DeviceState.AWAITING_LOADING
    loading = DeviceState.LOADING
    execution = DeviceState.EXECUTION
    expected = {
        CommandType.LOGIN: all_modes,
        CommandType.CHANGE_PASSWORD: all_modes,
        CommandType.GET_DEVICE_STATE: all_modes,
        CommandType.SET_SCHEDULE: {DeviceState.IDLE, awaiting, execution},
        CommandType.FINISH_SCHEDULE: {awaiting, execution},
        CommandType.START_LOADING: {awaiting},
        CommandType.SET_DEVICE_TIME: {loading},
        CommandType.SELECT_LOADING_CELL: {loading},
        CommandType.COMPLETE_LOADING: {loading},
        CommandType.CANCEL_LOADING: {loading},
        CommandType.GET_EVENTS: all_modes,
        CommandType.ACKNOWLEDGE_EVENTS: all_modes,
    }
    assert set(controller.command_executor_factories) == {
        (command, mode)
        for command, modes in expected.items()
        for mode in modes
    }
