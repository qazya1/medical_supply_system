import logging
from copy import deepcopy
from datetime import datetime
from math import isfinite
from sqlite3 import Error as StorageError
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
    CellOperationResult,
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

_logger = logging.getLogger(__name__)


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
        self.device_timer = DeviceTimer(self.on_timer_tick)
        self.time_synchronized = False
        self.notified_cells: set[int] = set()
        self.loading_required_notified = False
        self._storage_failed = False
        self._tick_write_failed = False
        self._invalid_execution_clock = False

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
                if self.state == DeviceState.EXECUTION:
                    self._execution_ready()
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

    def receive_physical_event(self, event: PhysicalEvent) -> bool:
        with self.state_lock:
            if event.event == PhysicalEventType.BUTTON_PRESSED:
                return self.pushing_button_processing()

            cell = event.cell_id
            if cell is None:
                return False
            execution = self.state == DeviceState.EXECUTION
            if event.event == PhysicalEventType.OPENED_UNLOCKED_CELL:
                opened = self.cells_controller.on_cell_opened(cell, execution)
                if self.device.get_cell_state(cell) != CellState.OPENED:
                    return False
                if (
                    self.cells_loading_controller is not None
                    and self.state == DeviceState.LOADING
                ):
                    self.cells_loading_controller.cell_open_register(cell)
                events = [
                    self.make_event(
                        DeviceEventType.CELL_OPENED, {"cellId": cell}
                    )
                ]
                if not opened:
                    self._invalid_execution_clock = True
                    events.append(
                        self.make_event(
                            DeviceEventType.DEVICE_ERROR,
                            {
                                "errorCode": "STATE_MISMATCH",
                                "cellId": cell,
                            },
                        )
                    )
                    self.device.flashing_disable_led()
                saved = self._persist_change(events)
                if not saved:
                    self.device.flashing_disable_led()
                return saved and opened

            events = [
                self.make_event(DeviceEventType.CELL_CLOSED, {"cellId": cell})
            ]
            result = self.cells_controller.on_cell_closed(cell, execution)
            events.extend(self._cell_events(result, cell))
            saved = self._persist_change(events)
            if not saved or not result.success:
                self.device.flashing_disable_led()
            return saved and result.success

    def can_open_cell(self, cell_id: int) -> bool:
        if (
            self._storage_failed
            or not self.device.is_valid_cell(cell_id)
            or self.device.get_cell_state(cell_id) != CellState.UNLOCKED
            or self.cells_controller.get_selected_cell() != cell_id
        ):
            return False

        schedule = self.schedule_manager.get_schedule()
        if schedule is None or not any(
            entry.cell_id == cell_id for entry in schedule.entries
        ):
            return False
        if self.state == DeviceState.LOADING:
            return True

        return (
            self.state == DeviceState.EXECUTION
            and self._execution_ready()
            and cell_id in self.cells_controller.available_cells
        )

    def _execution_ready(self, due_ids: set[int] | None = None) -> bool:
        if (
            self._storage_failed
            or self._invalid_execution_clock
            or not self.time_synchronized
            or self.schedule_manager.get_schedule() is None
        ):
            return False

        if due_ids is None:
            due_ids = {
                entry.cell_id
                for entry in self.schedule_manager.get_due_entries(
                    self.device_timer.get_time()
                )
            }

        cells = self.cells_controller
        available = set(cells.available_cells)
        states = self.device.get_cells_states()
        accessible = [
            cell
            for cell, state in enumerate(states, 1)
            if state != CellState.LOCKED
        ]
        open_covers = {
            cell
            for cell, state in enumerate(states, 1)
            if state == CellState.OPENED
        }
        seen_opened = False
        partitioned = True
        for cell in cells.available_cells:
            if cell in cells.opened_cells:
                seen_opened = True
            elif seen_opened:
                partitioned = False
                break

        if (
            len(available) == len(cells.available_cells)
            and partitioned
            and open_covers <= cells.opened_cells <= available
            and (available | self.notified_cells) <= due_ids
            and (
                not accessible
                or (
                    accessible == [cells.selected_cell_id]
                    and accessible[0] in available
                )
            )
        ):
            return True

        self._invalid_execution_clock = True
        _logger.error(
            "Execution clock, queue or physical state disagrees; access disabled."
        )
        self._record_device_error("STATE_MISMATCH")
        return False

    def on_timer_tick(self) -> None:
        with self.state_lock:
            if self._storage_failed or self.state not in (
                DeviceState.EXECUTION,
                DeviceState.AWAITING_LOADING,
            ):
                return

            schedule = self.schedule_manager.get_schedule()
            if schedule is None:
                return

            due = self.schedule_manager.get_due_entries(
                self.device_timer.get_time()
            )
            if self.state == DeviceState.AWAITING_LOADING:
                if due and not self.loading_required_notified:
                    self.loading_required_notified = True
                    committed = False
                    try:
                        committed = self._save_tick([
                            self.make_event(DeviceEventType.LOADING_REQUIRED, None)
                        ])
                    finally:
                        if not committed:
                            self.loading_required_notified = False
                return

            if not self._execution_ready({entry.cell_id for entry in due}):
                return

            cells = self.cells_controller
            previous_queue = cells.available_cells.copy()
            previous_notified = self.notified_cells.copy()
            events = []
            changed = False
            for entry in due:
                cell = entry.cell_id
                if cells.add_available_cell(cell):
                    changed = True
                if (
                    cell not in cells.opened_cells
                    and cell not in self.notified_cells
                ):
                    self.notified_cells.add(cell)
                    events.append(
                        self.make_event(
                            DeviceEventType.INTAKE_DUE, {"cellId": cell}
                        )
                    )

            if not changed and not events:
                return

            committed = False
            try:
                committed = self._save_tick(events)
            finally:
                if not committed:
                    cells.available_cells = previous_queue
                    self.notified_cells = previous_notified
            if committed and events:
                self.device.signal_intake_due()

    def _save_tick(self, events: list[DeviceEvent]) -> bool:
        try:
            self.save_runtime_state(events)
        except (StorageError, ValueError, OverflowError):
            if not self._tick_write_failed:
                self._tick_write_failed = True
                _logger.error("Could not save schedule tick.")
                self._record_device_error("STORAGE_ERROR")
            return False

        self._tick_write_failed = False
        return True

    def _record_device_error(self, code: str) -> None:
        try:
            self.event_journal.register_event(
                self.make_event(
                    DeviceEventType.DEVICE_ERROR,
                    {"errorCode": code, "cellId": None},
                )
            )
        except (StorageError, ValueError, OverflowError):
            self._storage_failed = True
            _logger.error(
                "Device storage unavailable; schedule execution paused."
            )

    def install_schedule(self, schedule: Schedule) -> CommandAnswerCode:
        current = self.schedule_manager.get_schedule()
        if self.state not in (
            DeviceState.IDLE,
            DeviceState.AWAITING_LOADING,
            DeviceState.EXECUTION,
        ):
            return CommandAnswerCode.INVALID_MODE
        if not self.schedule_manager.validate_schedule(schedule) or (
            current is not None and current.id == schedule.id
        ):
            return CommandAnswerCode.INVALID_DATA

        before = self._runtime_snapshot()
        locked, events = self._lock_cells()
        if not locked.success:
            return self._save_cell_result(locked, events)

        self.schedule_manager.set_schedule(schedule)
        self._reset_cycle()
        self.create_loading_controller()
        self._change_state(DeviceState.AWAITING_LOADING)
        return self._commit_transition(before, current, events)

    def finish_schedule(self, schedule_id: int) -> CommandAnswerCode:
        return self._transition_loading(schedule_id, DeviceState.IDLE)

    def start_loading(self, schedule_id: int) -> CommandAnswerCode:
        return self._transition_loading(schedule_id, DeviceState.LOADING)

    def complete_loading(self, schedule_id: int) -> CommandAnswerCode:
        return self._transition_loading(schedule_id, DeviceState.EXECUTION)

    def cancel_loading(self, schedule_id: int) -> CommandAnswerCode:
        return self._transition_loading(
            schedule_id, DeviceState.AWAITING_LOADING
        )

    def _transition_loading(
        self, schedule_id: int, target: DeviceState
    ) -> CommandAnswerCode:
        allowed = {
            DeviceState.LOADING: (DeviceState.AWAITING_LOADING,),
            DeviceState.EXECUTION: (DeviceState.LOADING,),
            DeviceState.AWAITING_LOADING: (DeviceState.LOADING,),
            DeviceState.IDLE: (
                DeviceState.AWAITING_LOADING,
                DeviceState.EXECUTION,
            ),
        }
        if self.state not in allowed[target]:
            return CommandAnswerCode.INVALID_MODE
        current = self.schedule_manager.get_schedule()
        if current is None or current.id != schedule_id:
            return CommandAnswerCode.INVALID_DATA
        if target == DeviceState.EXECUTION and not self.time_synchronized:
            return CommandAnswerCode.INVALID_MODE

        before = self._runtime_snapshot()
        locked, events = self._lock_cells()
        if not locked.success:
            return self._save_cell_result(locked, events)

        self.cells_controller.clear_selection()
        if target == DeviceState.IDLE:
            self.schedule_manager.finish_schedule(schedule_id)
            self._reset_cycle()
        elif target == DeviceState.EXECUTION:
            self.destroy_loading_controller()
        else:
            self.time_synchronized = False
            self.create_loading_controller()

        self._change_state(target)
        return self._commit_transition(before, current, events)

    def select_loading_cell(
        self, schedule_id: int, cell_id: int
    ) -> CommandAnswerCode:
        if self.state != DeviceState.LOADING:
            return CommandAnswerCode.INVALID_MODE
        schedule = self.schedule_manager.get_schedule()
        if (
            schedule is None
            or schedule.id != schedule_id
            or not any(entry.cell_id == cell_id for entry in schedule.entries)
        ):
            return CommandAnswerCode.INVALID_DATA
        if self._storage_failed:
            return CommandAnswerCode.ERROR

        before = self._runtime_snapshot()
        result = self.cells_controller.select_loading_cell(cell_id)
        events = self._cell_events(result, cell_id)
        if not result.success:
            return self._save_cell_result(result, events)
        return self._commit_transition(before, schedule, events)

    def set_device_time(self, current_time: datetime) -> CommandAnswerCode:
        if self.state != DeviceState.LOADING:
            return CommandAnswerCode.INVALID_MODE
        if current_time.tzinfo is not None:
            return CommandAnswerCode.INVALID_DATA
        if self._storage_failed:
            return CommandAnswerCode.ERROR

        before = self._runtime_snapshot()
        self.device_timer.set_time(current_time)
        self.time_synchronized = True
        return self._commit_transition(
            before, self.schedule_manager.get_schedule(), []
        )

    def get_state(self) -> DeviceStateInfo:
        with self.state_lock:
            schedule = self.schedule_manager.get_schedule()
            loading = self.cells_loading_controller
            return DeviceStateInfo(
                mode=self.state,
                schedule_id=schedule.id if schedule is not None else None,
                cells_states=self.device.get_cells_states(),
                selected_cell_id=self.cells_controller.get_selected_cell(),
                loading_opened_cells=(
                    loading.get_cells_opened_info() if loading else None
                ),
                time_synchronized=self.time_synchronized,
            )

    def _reset_cycle(self) -> None:
        self._invalid_execution_clock = False
        self.cells_controller.reset_access()
        self.destroy_loading_controller()
        self.notified_cells.clear()
        self.loading_required_notified = False
        self.time_synchronized = False

    def _lock_cells(self) -> tuple[CellOperationResult, list[DeviceEvent]]:
        if self._storage_failed:
            return CellOperationResult(False, [], "STORAGE_ERROR"), []
        result = self.cells_controller.lock_all_cells()
        return result, self._cell_events(result)

    def _cell_events(
        self, result: CellOperationResult, cell: int | None = None
    ) -> list[DeviceEvent]:
        types = {
            CellState.LOCKED: DeviceEventType.CELL_LOCKED,
            CellState.UNLOCKED: DeviceEventType.CELL_UNLOCKED,
        }
        events = [
            self.make_event(types[state], {"cellId": changed})
            for changed, state in result.changes
        ]
        if result.error in ("LOCK_FAILED", "UNLOCK_FAILED"):
            events.append(
                self.make_event(
                    DeviceEventType.DEVICE_ERROR,
                    {
                        "errorCode": result.error,
                        "cellId": (
                            result.failed_cell_id
                            if result.failed_cell_id is not None
                            else cell
                        ),
                    },
                )
            )
        return events

    def _save_cell_result(
        self, result: CellOperationResult, events: list[DeviceEvent]
    ) -> CommandAnswerCode:
        if events and not self._persist_change(events):
            return CommandAnswerCode.ERROR
        if result.success:
            return CommandAnswerCode.SUCCESS
        return {
            "CELL_OPEN": CommandAnswerCode.CELL_OPEN,
            "INVALID_DATA": CommandAnswerCode.INVALID_DATA,
        }.get(result.error, CommandAnswerCode.ERROR)

    def _commit_transition(
        self,
        before: DeviceRuntimeState,
        previous: Schedule | None,
        events: list[DeviceEvent],
    ) -> CommandAnswerCode:
        return (
            CommandAnswerCode.SUCCESS
            if self._persist_change(events, before, previous)
            else CommandAnswerCode.ERROR
        )

    def _persist_change(
        self,
        events: list[DeviceEvent],
        before: DeviceRuntimeState | None = None,
        previous: Schedule | None = None,
    ) -> bool:
        try:
            with self.memory_driver.transaction():
                if (
                    before is not None
                    and self.schedule_manager.get_schedule() is not previous
                ):
                    self.schedule_manager.write_schedule()
                self._write_runtime_state(events)
            return True
        except (StorageError, ValueError, OverflowError):
            _logger.error("Could not save device state.")
            if before is not None:
                self.schedule_manager.schedule = previous
                self._restore_logical_state(before)
            self.cells_controller.reconcile_physical_states()
            try:
                self.save_runtime_state(
                    [
                        *events,
                        self.make_event(
                            DeviceEventType.DEVICE_ERROR,
                            {
                                "errorCode": "STORAGE_ERROR",
                                "cellId": None,
                            },
                        ),
                    ]
                )
            except (StorageError, ValueError, OverflowError):
                self._storage_failed = True
                _logger.error(
                    "Device storage unavailable; physical access disabled until restart."
                )
                self._record_device_error("STORAGE_ERROR")
            return False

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

    def pushing_button_processing(self) -> bool:
        executor = self.current_command
        if (
            isinstance(executor, ChangePasswordCommandExecutor)
            and executor.is_awaiting_confirmation()
        ):
            executor.ack_hardware_accept()
            return True

        if self.state == DeviceState.LOADING and not self._storage_failed:
            result = self.cells_controller.unlock_selected_cell()
        elif self.state == DeviceState.EXECUTION and self._execution_ready():
            result = self.cells_controller.unlock_next_available_cell()
        else:
            self.device.flashing_disable_led()
            return True

        events = self._cell_events(
            result, self.cells_controller.get_selected_cell()
        )
        code = self._save_cell_result(result, events)
        if code == CommandAnswerCode.SUCCESS:
            self.device.flashing_allow_led()
        else:
            self.device.flashing_disable_led()
        return code != CommandAnswerCode.ERROR

    def _change_state(self, new_state: DeviceState) -> None:
        self.state = new_state

    def create_loading_controller(self) -> None:
        if self.cells_loading_controller is None:
            self.cells_loading_controller = CellsLoadingController(
                self.device.get_cell_count()
            )

    def destroy_loading_controller(self) -> None:
        self.cells_loading_controller = None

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
        self._restore_logical_state(snapshot)

    def _restore_logical_state(self, snapshot: DeviceRuntimeState) -> None:
        self.cells_controller.restore_access(
            snapshot.available_cells,
            snapshot.opened_cells,
            snapshot.selected_loading_cell_id,
        )
        self.cells_controller.reconcile_physical_states()
        if snapshot.mode == DeviceState.EXECUTION:
            self.cells_controller.restore_execution_selection()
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
        self.memory_driver.write_runtime_state(self._runtime_snapshot())
        for event in events:
            self.event_journal.register_event(event)

    def _runtime_snapshot(self) -> DeviceRuntimeState:
        schedule = self.schedule_manager.get_schedule()
        loading = self.cells_loading_controller
        return DeviceRuntimeState(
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
