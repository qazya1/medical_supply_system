from device.main import create_app
from device.models.contracts import (
    CellState,
    DeviceState,
)


def test_empty_database_starts_in_idle(database_path: str) -> None:
    """T-01. Инициализация. Первый запуск устройства.

    На пустой временной SQLite создать приложение с заводскими данными
    и тремя ячейками, затем проверить контроллер и маршруты симулятора.
    Устройство должно быть в IDLE с закрытыми замками и пустой очередью,
    а заводской пароль должен храниться в виде хеша с солью. Симулятор
    доступен, но открытие и закрытие заблокированной ячейки отклоняются.
    """
    app = create_app(database_path, 3, "factory", "test-password")
    controller = app.extensions["device_controller"]
    try:
        assert controller.state == DeviceState.IDLE
        assert controller.schedule_manager.get_schedule() is None
        assert controller.device.get_cells_states() == [CellState.LOCKED] * 3
        assert controller.cells_controller.available_cells == []
        assert controller.cells_loading_controller is None
        assert controller.current_command is None
        assert controller.device_timer._thread is None

        credentials = controller.memory_driver.read_credentials()
        assert credentials["login"] == "factory"
        assert credentials["password_hash"] != b"test-password"
        assert len(credentials["salt"]) >= 16
        assert credentials["iterations"] >= 600_000

        client = app.test_client()
        assert client.post("/api/command", json={}).status_code == 400
        assert client.post("/simulation/button").status_code == 204
        assert client.get("/simulation").status_code == 200
        assert (
            client.get("/simulation/state").json["cellsStates"]
            == ["LOCKED"] * 3
        )
        assert client.post("/simulation/cells/1/open").status_code == 409
        assert client.post("/simulation/cells/1/close").status_code == 409
    finally:
        controller.shutdown()
