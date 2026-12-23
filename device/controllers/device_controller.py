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
    ClientAnswer,
    ClientMessage,
    CommandAnswerCode,
    CommandType,
    DeviceEvent,
    DeviceEventType,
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
        self.cells_controller: CellsController | None = None
        self.cells_loading_controller: CellsLoadingController | None = None
        self.device_timer: DeviceTimer | None = None
        self.time_synchronized = False
        self.notified_cells: set[int] = set()
        self.loading_required_notified = False

    def initialize(self) -> None:
        raise NotImplementedError

    def shutdown(self) -> None:
        raise NotImplementedError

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
        raise NotImplementedError

    def save_runtime_state(self, events: list[DeviceEvent]) -> None:
        raise NotImplementedError

    def make_event(
        self, event_type: DeviceEventType, data: dict[str, Any] | None
    ) -> DeviceEvent:
        raise NotImplementedError
