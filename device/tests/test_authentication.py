from concurrent.futures import ThreadPoolExecutor
from datetime import datetime
from hashlib import sha256
from sqlite3 import OperationalError
from threading import Event

import pytest

from device.commands import executors
from device.main import create_app
from device.models.contracts import CommandType, DeviceState


@pytest.fixture
def app(database_path: str):
    application = create_app(database_path, 3, "operator", "test-factory")
    try:
        yield application
    finally:
        application.extensions["device_controller"].shutdown()


def command(client, name, data, token=None):
    response = client.post(
        "/api/command",
        json={
            "messageId": 15,
            "command": name,
            "data": data,
            "clientSessionToken": token,
        },
    )
    assert response.status_code == 200
    assert response.json["messageId"] == 15
    return response.json


def login(client, password):
    return command(
        client, "LOGIN", {"login": "operator", "password": password}
    )


def change(client, token, password="test-replacement"):
    return command(
        client,
        "CHANGE_PASSWORD",
        {"temporaryToken": token, "newPassword": password},
    )


def test_factory_login_only_grants_temporary_authority(app):
    client = app.test_client()
    controller = app.extensions["device_controller"]

    assert login(client, "wrong")["result"] == "INVALID_CREDENTIALS"
    first = login(client, "test-factory")
    assert first["result"] == "PASSWORD_CHANGE_REQUIRED"
    token = first["data"]["token"]
    assert len(token) == 64
    assert first["data"] == {
        "token": token,
        "expiresAt": None,
        "cellCount": None,
    }
    assert controller.memory_driver.read_session_token() is None
    assert (
        controller.users_manager.temporary_token_hash
        == sha256(token.encode()).hexdigest()
    )
    assert (
        command(client, "GET_DEVICE_STATE", None, token)["result"]
        == "INVALID_TOKEN"
    )

    renewed = login(client, "test-factory")["data"]["token"]
    assert token != renewed
    assert change(client, token)["result"] == "INVALID_TOKEN"
    assert change(client, renewed, "test-factory")["result"] == "INVALID_DATA"
    assert change(client, renewed, "short")["result"] == "INVALID_DATA"


def confirm_change(app, token, monkeypatch):
    controller = app.extensions["device_controller"]
    key = CommandType.CHANGE_PASSWORD, DeviceState.IDLE
    original_factory = controller.command_executor_factories[key]
    waiting = Event()

    def factory():
        executor = original_factory()
        wait = executor.hardware_accepted.wait

        def signal_and_wait(timeout=None):
            waiting.set()
            return wait(timeout)

        monkeypatch.setattr(
            executor.hardware_accepted, "wait", signal_and_wait
        )
        return executor

    monkeypatch.setitem(controller.command_executor_factories, key, factory)
    monkeypatch.setattr(executors, "_CONFIRMATION_TIMEOUT", 2)
    with ThreadPoolExecutor(max_workers=1) as pool:
        future = pool.submit(lambda: change(app.test_client(), token))
        assert waiting.wait(3)
        button_client = app.test_client()
        assert login(button_client, "test-factory")["result"] == "BUSY"
        assert button_client.post("/simulation/button").status_code == 204
        result = future.result(4)

    assert controller.current_command is None
    return result


def test_confirmed_change_creates_ordinary_session(app, monkeypatch):
    client = app.test_client()
    controller = app.extensions["device_controller"]
    assert client.post("/simulation/button").status_code == 204
    temporary = login(client, "test-factory")["data"]["token"]

    result = confirm_change(app, temporary, monkeypatch)

    assert result["result"] == "SUCCESS"
    ordinary = result["data"]["token"]
    expiry = datetime.fromisoformat(result["data"]["expiresAt"])
    assert expiry.utcoffset() is not None
    assert result["data"]["cellCount"] == 3
    assert controller.memory_driver.read_session_token() == (
        sha256(ordinary.encode()).hexdigest(),
        expiry,
    )
    assert controller.users_manager.temporary_token_hash is None
    assert (
        command(client, "GET_DEVICE_STATE", None, ordinary)["result"]
        == "SUCCESS"
    )
    assert login(client, "test-factory")["result"] == "INVALID_CREDENTIALS"

    renewed = login(client, "test-replacement")
    assert renewed["result"] == "SUCCESS"
    assert renewed["data"]["token"] != ordinary
    assert (
        command(client, "GET_DEVICE_STATE", None, ordinary)["result"]
        == "INVALID_TOKEN"
    )


def test_confirmation_timeout_keeps_factory_password_and_allows_retry(
    app, monkeypatch
):
    client = app.test_client()
    controller = app.extensions["device_controller"]
    original = controller.memory_driver.read_credentials()
    token = login(client, "test-factory")["data"]["token"]
    expiry = controller.users_manager.temporary_token_expires_at
    monkeypatch.setattr(executors, "_CONFIRMATION_TIMEOUT", 0.01)

    assert change(client, token)["result"] == "CONFIRMATION_TIMEOUT"
    assert client.post("/simulation/button").status_code == 204
    assert controller.memory_driver.read_credentials() == original
    assert controller.memory_driver.read_session_token() is None
    assert controller.users_manager.temporary_token_expires_at == expiry
    assert confirm_change(app, token, monkeypatch)["result"] == "SUCCESS"


def test_failed_session_write_rolls_back_password_change(app, monkeypatch):
    controller = app.extensions["device_controller"]
    memory = controller.memory_driver
    original = memory.read_credentials()
    token = login(app.test_client(), "test-factory")["data"]["token"]

    def fail_write(*_):
        raise OperationalError("test write failure")

    monkeypatch.setattr(memory, "write_session_token", fail_write)
    assert confirm_change(app, token, monkeypatch)["result"] == "ERROR"
    assert memory.read_credentials() == original
    assert memory.read_session_token() is None
    assert controller.users_manager.validate_temporary_token(token)
