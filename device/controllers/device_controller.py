from math import isfinite
from datetime import datetime
from threading import RLock
from typing import Any, Callable

from device.commands.base import DeviceCommandExecutor
from device.controllers.cells_controller import CellsController
from device.controllers.cells_loading_controller import CellsLoadingController
from device.controllers.device_timer import DeviceTimer
from device.managers.event_journal import EventJournal
from device.managers.schedule_manager import ScheduleManager
from device.managers.users_manager import UsersManager
from device.models.contracts import (
    CellState,
    ClientAnswer,
    ClientMessage,
    CommandAnswerCode,
    CommandType,
    DeviceEvent,
    DeviceEventType,
    DeviceRuntimeState,
    DeviceState,
    DeviceStateInfo,
    PhysicalEvent,
    Schedule,
)
from device.physical.physical_device import PhysicalDevice
from device.storage.memory_driver import MemoryDriver


class DeviceController:
    def __init__(
        self,
        device: PhysicalDevice,
        memory_driver: MemoryDriver,
        users_manager: UsersManager,
        schedule_manager: ScheduleManager,
        event_journal: EventJournal,
        state_lock: RLock,
    ) -> None:
        self.state_lock = state_lock
        self.device = device
        self.memory_driver = memory_driver
        self.users_manager = users_manager
        self.schedule_manager = schedule_manager
        self.event_journal = event_journal
        self.current_command: DeviceCommandExecutor | None = None
        self.command_executor_factories: dict[
            tuple[CommandType, DeviceState],
            Callable[[], DeviceCommandExecutor],
        ] = {}
        self.state = DeviceState.IDLE
        self.cells_controller = CellsController(device)
        self.cells_loading_controller: CellsLoadingController | None = None
        self.device_timer = DeviceTimer()
        self.time_synchronized = False
        self.notified_cells: set[int] = set()
        self.loading_required_notified = False

    def initialize(
        self,
        factory_login: str | None = None,
        factory_password: str | None = None,
        *,
        start_timer: bool = True,
    ) -> None:
        try:
            with self.state_lock:
                self.memory_driver.initialize()
                with self.memory_driver.transaction():
                    self.users_manager.ensure_factory_credentials(
                        factory_login, factory_password
                    )
                    self.init_all_from_memory()
                if start_timer:
                    self.device_timer.start()
        except BaseException:
            self.shutdown()
            raise

    def shutdown(self) -> None:
        try:
            self.device_timer.stop()
        finally:
            self.memory_driver.close()

    def command_execution(self, message: ClientMessage) -> ClientAnswer:
        raise NotImplementedError

    def receive_physical_event(self, event: PhysicalEvent) -> None:
        raise NotImplementedError

    def on_timer_tick(self) -> None:
        raise NotImplementedError

    def install_schedule(self, schedule: Schedule) -> CommandAnswerCode:
        raise NotImplementedError

    def finish_schedule(self, schedule_id: int) -> CommandAnswerCode:
        raise NotImplementedError

    def start_loading(self, schedule_id: int) -> CommandAnswerCode:
        raise NotImplementedError

    def complete_loading(self, schedule_id: int) -> CommandAnswerCode:
        raise NotImplementedError

    def cancel_loading(self, schedule_id: int) -> CommandAnswerCode:
        raise NotImplementedError

    def select_loading_cell(
        self, schedule_id: int, cell_id: int
    ) -> CommandAnswerCode:
        raise NotImplementedError

    def set_device_time(self, current_time: datetime) -> CommandAnswerCode:
        raise NotImplementedError

    def get_state(self) -> DeviceStateInfo:
        raise NotImplementedError

    def create_command_executor(
        self, command_type: CommandType
    ) -> DeviceCommandExecutor | None:
        raise NotImplementedError

    def release_command(self) -> None:
        raise NotImplementedError

    def register_command_executor_factories(self) -> None:
        raise NotImplementedError

    def pushing_button_processing(self) -> None:
        raise NotImplementedError

    def _change_state(self, new_state: DeviceState) -> None:
        raise NotImplementedError

    def create_loading_controller(self) -> None:
        raise NotImplementedError

    def destroy_loading_controller(self) -> None:
        raise NotImplementedError

    def init_all_from_memory(self) -> None:
        self.schedule_manager.restore_schedule()
        schedule = self.schedule_manager.get_schedule()
        snapshot = self.memory_driver.read_runtime_state()
        if snapshot is None:
            if schedule is not None:
                raise ValueError("Stored schedule has no device snapshot.")
            snapshot = DeviceRuntimeState(
                mode=DeviceState.IDLE,
                schedule_id=None,
                available_cells=[],
                opened_cells=[],
                selected_loading_cell_id=None,
                loading_opened_cells=[],
                notified_cells=[],
                loading_required_notified=False,
                time_synchronized=False,
                clock_offset=None,
                physical_cell_states=self.device.get_cells_states(),
            )
            self.memory_driver.write_runtime_state(snapshot)
        self._validate_snapshot(snapshot, schedule)

        self.device.restore_cell_states(snapshot.physical_cell_states)
        self.cells_controller.restore_access(
            snapshot.available_cells,
            snapshot.opened_cells,
            snapshot.selected_loading_cell_id,
        )
        self.cells_controller.reconcile_physical_states()
        if snapshot.mode in (
            DeviceState.LOADING,
            DeviceState.AWAITING_LOADING,
        ):
            loading = CellsLoadingController(self.device.get_cell_count())
            loading.restore_opened_cells(snapshot.loading_opened_cells)
            self.cells_loading_controller = loading
        else:
            self.cells_loading_controller = None

        self.device_timer.restore_clock(snapshot.clock_offset)
        self.current_command = None
        self.state = snapshot.mode
        self.notified_cells = set(snapshot.notified_cells)
        self.loading_required_notified = snapshot.loading_required_notified
        self.time_synchronized = snapshot.time_synchronized

    def _validate_snapshot(
        self, snapshot: DeviceRuntimeState, schedule: Schedule | None
    ) -> None:
        states = snapshot.physical_cell_states
        if len(states) != self.device.get_cell_count():
            raise ValueError("Stored cell count differs from configuration.")
        expected_id = schedule.id if schedule is not None else None
        if (
            snapshot.schedule_id != expected_id
            or (
                snapshot.schedule_id is not None
                and type(snapshot.schedule_id) is not int
            )
            or (snapshot.mode == DeviceState.IDLE) != (schedule is None)
        ):
            raise ValueError("Stored mode and schedule do not agree.")

        scheduled = (
            {entry.cell_id for entry in schedule.entries}
            if schedule
            else set()
        )
        for cell_ids in (
            snapshot.available_cells,
            snapshot.opened_cells,
            snapshot.loading_opened_cells,
            snapshot.notified_cells,
        ):
            if (
                not isinstance(cell_ids, list)
                or any(
                    type(cell) is not int or cell not in scheduled
                    for cell in cell_ids
                )
                or len(set(cell_ids)) != len(cell_ids)
            ):
                raise ValueError("Invalid cell IDs in device snapshot.")

        selected = snapshot.selected_loading_cell_id
        if selected is not None and (
            type(selected) is not int
            or selected not in scheduled
            or snapshot.mode != DeviceState.LOADING
        ):
            raise ValueError("Invalid selected loading cell.")

        accessible = [
            cell
            for cell, state in enumerate(states, 1)
            if state != CellState.LOCKED
        ]
        if len(accessible) > 1 or any(
            cell not in scheduled for cell in accessible
        ):
            raise ValueError("Invalid physical access in device snapshot.")
        if snapshot.mode == DeviceState.AWAITING_LOADING and accessible:
            raise ValueError("Cells must be locked while awaiting loading.")
        if (
            snapshot.mode == DeviceState.LOADING
            and accessible
            and accessible != [selected]
        ):
            raise ValueError(
                "Physical access does not match the loading selection."
            )
        if snapshot.mode != DeviceState.EXECUTION and (
            snapshot.available_cells or snapshot.opened_cells
        ):
            raise ValueError("Execution access exists outside execution mode.")
        if snapshot.mode not in (
            DeviceState.LOADING,
            DeviceState.AWAITING_LOADING,
        ):
            if snapshot.loading_opened_cells:
                raise ValueError(
                    "Loading progress exists outside a loading cycle."
                )

        if (
            type(snapshot.time_synchronized) is not bool
            or type(snapshot.loading_required_notified) is not bool
        ):
            raise ValueError("Invalid flags in device snapshot.")
        offset = snapshot.clock_offset
        if offset is not None and (
            type(offset) not in (int, float) or not isfinite(offset)
        ):
            raise ValueError("Invalid clock offset in device snapshot.")
        if snapshot.time_synchronized and offset is None:
            raise ValueError(
                "Synchronized device snapshot has no clock offset."
            )
        if (
            snapshot.mode == DeviceState.EXECUTION
            and not snapshot.time_synchronized
        ):
            raise ValueError("Execution requires a synchronized device clock.")

    def save_runtime_state(self, events: list[DeviceEvent]) -> None:
        raise NotImplementedError

    def make_event(
        self, event_type: DeviceEventType, data: dict[str, Any] | None
    ) -> DeviceEvent:
        raise NotImplementedError
