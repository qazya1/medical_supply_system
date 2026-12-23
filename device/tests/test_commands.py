import pytest

from device.main import create_app
from device.models.contracts import (
    CommandType,
    DeviceState,
)

@pytest.fixture
def app(database_path: str):
    application = create_app(database_path, 3, "factory", "test-password")
    controller = application.extensions["device_controller"]
    try:
        yield application
    finally:
        controller.shutdown()


def test_registered_modes_match_protocol(app) -> None:
    """T-02. CMD. Матрица команд и режимов.

    После инициализации приложения построить ожидаемую матрицу для всех
    двенадцати команд. Сравнить её с ключами зарегистрированных фабрик.
    Должны присутствовать ровно те пары команды и режима, которые
    разрешены протоколом.
    """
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
