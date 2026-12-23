from copy import deepcopy
from datetime import datetime
from math import isfinite
from threading import RLock
from typing import Any, Callable

from device.commands.base import DeviceCommandExecutor
from device.commands.executors import (
    AcknowledgeEventsCommandExecutor,
    CancelLoadingCommandExecutor,
    ChangePasswordCommandExecutor,
    CompleteLoadingCommandExecutor,
    FinishScheduleCommandExecutor,
    GetDeviceStateCommandExecutor,
    GetEventsCommandExecutor,
    LoginCommandExecutor,
    SelectLoadingCellCommandExecutor,
    SetDeviceTimeCommandExecutor,
    SetScheduleCommandExecutor,
    StartLoadingCommandExecutor,
)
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
    PhysicalEventType,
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
                self.register_command_executor_factories()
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
        with self.state_lock:
            if self.current_command is not None:
                return ClientAnswer(message.message_id, CommandAnswerCode.BUSY)

            executor = self.create_command_executor(message.command)
            if executor is None:
                return ClientAnswer(
                    message.message_id, CommandAnswerCode.INVALID_MODE
                )

            self.current_command = executor
            if message.command != CommandType.CHANGE_PASSWORD:
                try:
                    return self._execute(executor, message)
                finally:
                    self.release_command()

        # The password executor owns its lock around preparation and completion.
        try:
            return self._execute(executor, message)
        finally:
            with self.state_lock:
                self.release_command()

    @staticmethod
    def _execute(
        executor: DeviceCommandExecutor, message: ClientMessage
    ) -> ClientAnswer:
        try:
            return executor.execute(message)
        except NotImplementedError:
            return ClientAnswer(message.message_id, CommandAnswerCode.ERROR)

    def receive_physical_event(self, event: PhysicalEvent) -> None:
        with self.state_lock:
            if event.event == PhysicalEventType.BUTTON_PRESSED:
                self.pushing_button_processing()
                return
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
        factory = self.command_executor_factories.get(
            (command_type, self.state)
        )
        return factory() if factory is not None else None

    def release_command(self) -> None:
        self.current_command = None

    def register_command_executor_factories(self) -> None:
        all_modes = tuple(DeviceState)
        awaiting = DeviceState.AWAITING_LOADING
        loading = DeviceState.LOADING
        execution = DeviceState.EXECUTION
        cell_count = self.device.get_cell_count()
        registrations = (
            (
                CommandType.LOGIN,
                all_modes,
                lambda: LoginCommandExecutor(self.users_manager, cell_count),
            ),
            (
                CommandType.CHANGE_PASSWORD,
                all_modes,
                lambda: ChangePasswordCommandExecutor(
                    self.users_manager, cell_count, self.state_lock
                ),
            ),
            (
                CommandType.GET_DEVICE_STATE,
                all_modes,
                lambda: GetDeviceStateCommandExecutor(self),
            ),
            (
                CommandType.SET_SCHEDULE,
                (DeviceState.IDLE, awaiting, execution),
                lambda: SetScheduleCommandExecutor(self),
            ),
            (
                CommandType.FINISH_SCHEDULE,
                (awaiting, execution),
                lambda: FinishScheduleCommandExecutor(self),
            ),
            (
                CommandType.START_LOADING,
                (awaiting,),
                lambda: StartLoadingCommandExecutor(self),
            ),
            (
                CommandType.SET_DEVICE_TIME,
                (loading,),
                lambda: SetDeviceTimeCommandExecutor(self),
            ),
            (
                CommandType.SELECT_LOADING_CELL,
                (loading,),
                lambda: SelectLoadingCellCommandExecutor(self),
            ),
            (
                CommandType.COMPLETE_LOADING,
                (loading,),
                lambda: CompleteLoadingCommandExecutor(self),
            ),
            (
                CommandType.CANCEL_LOADING,
                (loading,),
                lambda: CancelLoadingCommandExecutor(self),
            ),
            (
                CommandType.GET_EVENTS,
                all_modes,
                lambda: GetEventsCommandExecutor(self.event_journal),
            ),
            (
                CommandType.ACKNOWLEDGE_EVENTS,
                all_modes,
                lambda: AcknowledgeEventsCommandExecutor(self.event_journal),
            ),
        )
        self.command_executor_factories = {
            (command, mode): factory
            for command, modes, factory in registrations
            for mode in modes
        }

    def pushing_button_processing(self) -> None:
        executor = self.current_command
        if (
            isinstance(executor, ChangePasswordCommandExecutor)
            and executor.is_awaiting_confirmation()
        ):
            executor.ack_hardware_accept()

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
        with self.state_lock, self.memory_driver.transaction():
            self._write_runtime_state(events)

    def _write_runtime_state(self, events: list[DeviceEvent]) -> None:
        # Keep these writes together so a mode transition can include its
        # schedule write under the same lock and transaction.
        schedule = self.schedule_manager.get_schedule()
        loading = self.cells_loading_controller
        snapshot = DeviceRuntimeState(
            mode=self.state,
            schedule_id=schedule.id if schedule is not None else None,
            available_cells=list(self.cells_controller.available_cells),
            opened_cells=sorted(self.cells_controller.opened_cells),
            selected_loading_cell_id=(
                self.cells_controller.selected_cell_id
                if self.state == DeviceState.LOADING
                else None
            ),
            loading_opened_cells=(
                loading.get_cells_opened_info() if loading else []
            ),
            notified_cells=sorted(self.notified_cells),
            loading_required_notified=self.loading_required_notified,
            time_synchronized=self.time_synchronized,
            clock_offset=self.device_timer.get_clock_offset(),
            physical_cell_states=self.device.get_cells_states(),
        )
        self.memory_driver.write_runtime_state(snapshot)
        for event in events:
            self.event_journal.register_event(event)

    def make_event(
        self, event_type: DeviceEventType, data: dict[str, Any] | None
    ) -> DeviceEvent:
        with self.state_lock:
            schedule = self.schedule_manager.get_schedule()
            return DeviceEvent(
                event_id=None,
                event_type=event_type,
                occurred_at=self.device_timer.get_time(),
                schedule_id=schedule.id if schedule is not None else None,
                device_mode=self.state,
                data=deepcopy(data),
            )
