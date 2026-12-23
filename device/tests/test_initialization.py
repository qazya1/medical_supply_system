from datetime import datetime, timezone
from threading import Event

import pytest

from device.controllers.device_timer import DeviceTimer
from device.main import create_app
from device.models.contracts import (
    CellState,
    DeviceRuntimeState,
    DeviceState,
    Schedule,
    ScheduleEntry,
)
from device.storage.memory_driver import MemoryDriver


def test_empty_database_starts_in_idle(database_path: str) -> None:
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


def test_restart_restores_loading_snapshot_and_credentials(
    database_path: str,
) -> None:
    app = create_app(database_path, 3, "factory", "test-password")
    controller = app.extensions["device_controller"]
    memory = controller.memory_driver
    schedule = Schedule(3, [ScheduleEntry(datetime(2027, 1, 1), 2)])
    snapshot = DeviceRuntimeState(
        mode=DeviceState.LOADING,
        schedule_id=3,
        available_cells=[],
        opened_cells=[],
        selected_loading_cell_id=2,
        loading_opened_cells=[2],
        notified_cells=[],
        loading_required_notified=True,
        time_synchronized=True,
        clock_offset=120.0,
        physical_cell_states=[
            CellState.LOCKED,
            CellState.OPENED,
            CellState.LOCKED,
        ],
    )
    try:
        original_credentials = memory.read_credentials()
        with memory.transaction():
            memory.write_schedule(schedule)
            memory.write_runtime_state(snapshot)
            memory.write_session_token(
                "test-hash", datetime(2027, 1, 1, tzinfo=timezone.utc)
            )
    finally:
        controller.shutdown()

    restarted = create_app(database_path, 3, "ignored", "ignored")
    controller = restarted.extensions["device_controller"]
    try:
        assert (
            controller.memory_driver.read_credentials() == original_credentials
        )
        assert controller.memory_driver.read_session_token() == (
            "test-hash",
            datetime(2027, 1, 1, tzinfo=timezone.utc),
        )
        assert controller.memory_driver.read_runtime_state() == snapshot
        assert controller.schedule_manager.get_schedule() == schedule
        assert controller.state == DeviceState.LOADING
        assert (
            controller.device.get_cells_states()
            == snapshot.physical_cell_states
        )
        assert (
            controller.cells_controller.cells_states
            == snapshot.physical_cell_states
        )
        assert controller.cells_controller.selected_cell_id == 2
        assert controller.cells_loading_controller.get_cells_opened_info() == [
            2
        ]
        assert controller.loading_required_notified
        assert controller.time_synchronized
        assert controller.device_timer.get_clock_offset() == pytest.approx(
            120.0, abs=1
        )
    finally:
        controller.shutdown()

    with pytest.raises(ValueError, match="cell count"):
        create_app(database_path, 4)
    memory = MemoryDriver(database_path)
    assert memory.read_runtime_state() == snapshot


def test_transaction_rolls_back_related_writes(database_path: str) -> None:
    memory = MemoryDriver(database_path)
    memory.initialize()
    try:
        with pytest.raises(RuntimeError, match="rollback"):
            with memory.transaction():
                memory.write_session_token(
                    "test-hash", datetime(2027, 1, 1, tzinfo=timezone.utc)
                )
                memory.write_schedule(Schedule(1, []))
                assert memory.read_session_token() is not None
                raise RuntimeError("rollback")
        assert memory.read_session_token() is None
        assert memory.read_schedule() is None
    finally:
        memory.close()


def test_timer_starts_once_and_stops() -> None:
    tick = Event()
    timer = DeviceTimer(tick.set)
    timer.start()
    thread = timer._thread
    try:
        timer.start()
        assert timer._thread is thread
        assert tick.wait(2)
    finally:
        timer.stop()
    assert thread is not None and not thread.is_alive()


def test_restart_keeps_execution_queue_in_saved_order(
    database_path: str,
) -> None:
    app = create_app(database_path, 3, "factory", "test-password")
    controller = app.extensions["device_controller"]
    scheduled_at = datetime(2026, 12, 24)
    try:
        memory = controller.memory_driver
        with memory.transaction():
            memory.write_schedule(
                Schedule(
                    5,
                    [
                        ScheduleEntry(scheduled_at, 1),
                        ScheduleEntry(scheduled_at, 2),
                        ScheduleEntry(scheduled_at, 3),
                    ],
                )
            )
            memory.write_runtime_state(
                DeviceRuntimeState(
                    mode=DeviceState.EXECUTION,
                    schedule_id=5,
                    available_cells=[3, 1],
                    opened_cells=[2],
                    selected_loading_cell_id=None,
                    loading_opened_cells=[],
                    notified_cells=[1, 2, 3],
                    loading_required_notified=False,
                    time_synchronized=True,
                    clock_offset=0.0,
                    physical_cell_states=[CellState.LOCKED] * 3,
                )
            )
    finally:
        controller.shutdown()

    restarted = create_app(database_path, 3)
    controller = restarted.extensions["device_controller"]
    try:
        assert controller.state == DeviceState.EXECUTION
        assert controller.cells_controller.available_cells == [3, 1]
        assert controller.cells_controller.opened_cells == {2}
        assert controller.notified_cells == {1, 2, 3}
        assert controller.cells_loading_controller is None
    finally:
        controller.shutdown()
