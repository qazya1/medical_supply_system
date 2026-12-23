from datetime import datetime, timedelta, timezone
from hashlib import sha256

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


def test_cancel_restart_and_resume_preserve_progress(app, database_path):
    """T-05. UC-03. Возобновление загрузки после отмены и перезапуска.

    Предусловия:
        Устройство и клиент Flask используют обычную тестовую сессию.
        В расписании назначены две ячейки из трёх.

    Действия:
        Установить план, начать загрузку, выбрать, открыть и закрыть первую
        ячейку. Отменить загрузку, попробовать установить тот же план и
        перезапустить устройство с той же БД. Возобновить загрузку, попробовать
        закончить без синхронизации, затем настроить часы и закончить загрузку.
        Проверить досрочное открытие и явно завершить расписание.

    Ожидаемый результат:
        Повторная установка отклоняется и сохраняется отметка открытия ячейки.
        После перезапуска режим AWAITING_LOADING и прогресс восстановлены.
        Переход в EXECUTION возможен после синхронизации, а раннее открытие
        отклоняется. Явное завершение возвращает IDLE и очищает текущее
        расписание. В журнале остаются четыре события.
    """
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
