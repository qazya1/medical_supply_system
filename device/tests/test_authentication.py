from concurrent.futures import ThreadPoolExecutor
from datetime import datetime
from hashlib import sha256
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
    """T-03. UC-01. Смена заводского пароля и выдача обычной сессии.

    Предусловия:
        Устройство с тремя ячейками использует заводскую учётную запись.
        Для запроса смены пароля и физической кнопки есть отдельные клиенты Flask.

    Действия:
        Нажать кнопку до начала сценария и войти с заводским паролем.
        С полученным временным токеном начать смену пароля. Дождаться
        готовности исполнителя, попробовать конкурентный вход и подтвердить
        смену кнопкой. Проверить доступ с обычным токеном и повторить вход
        с новым паролем.

    Ожидаемый результат:
        Конкурентный вход получает BUSY. После подтверждения устройство выдаёт
        обычный токен со сроком и числом ячеек, записывает его хеш и очищает
        временный токен. Заводской пароль отклоняется. Новый обычный вход
        выдаёт другой токен, а предыдущий получает INVALID_TOKEN.
    """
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
