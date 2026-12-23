from __future__ import annotations

from datetime import datetime
from threading import Event, RLock
from typing import TYPE_CHECKING, Any

from device.commands.base import DeviceCommandExecutor
from device.managers.event_journal import EventJournal
from device.managers.users_manager import UsersManager
from device.models.contracts import ClientAnswer, ClientMessage

if TYPE_CHECKING:
    from device.controllers.device_controller import DeviceController


class LoginCommandExecutor(DeviceCommandExecutor):
    def __init__(self, users_manager: UsersManager, cell_count: int) -> None:
        self.users_manager = users_manager
        self.cell_count = cell_count

    def execute(self, message: ClientMessage) -> ClientAnswer:
        raise NotImplementedError

    def _login(self, token: str, expires_at: datetime) -> ClientAnswer:
        raise NotImplementedError

    def _first_login(self, temporary_token: str) -> ClientAnswer:
        raise NotImplementedError


class ChangePasswordCommandExecutor(DeviceCommandExecutor):
    def __init__(
        self, users_manager: UsersManager, cell_count: int, state_lock: RLock
    ) -> None:
        self.users_manager = users_manager
        self.cell_count = cell_count
        self.state_lock = state_lock
        self.hardware_accepted = Event()
        self.awaiting_confirmation = False
        self.confirmation_deadline = 0.0
        self.temporary_token: str | None = None
        self.pending_credentials: dict[str, Any] | None = None

    def execute(self, message: ClientMessage) -> ClientAnswer:
        raise NotImplementedError

    def is_awaiting_confirmation(self) -> bool:
        raise NotImplementedError

    def ack_hardware_accept(self) -> None:
        raise NotImplementedError

    def _change_password(self, token: str, new_password: str) -> ClientAnswer:
        raise NotImplementedError


class GetDeviceStateCommandExecutor(DeviceCommandExecutor):
    def __init__(self, device: DeviceController) -> None:
        self.device = device

    def execute(self, message: ClientMessage) -> ClientAnswer:
        raise NotImplementedError


class SetDeviceTimeCommandExecutor(DeviceCommandExecutor):
    def __init__(self, device: DeviceController) -> None:
        self.device = device

    def execute(self, message: ClientMessage) -> ClientAnswer:
        raise NotImplementedError


class SetScheduleCommandExecutor(DeviceCommandExecutor):
    def __init__(self, device: DeviceController) -> None:
        self.device = device

    def execute(self, message: ClientMessage) -> ClientAnswer:
        raise NotImplementedError


class FinishScheduleCommandExecutor(DeviceCommandExecutor):
    def __init__(self, device: DeviceController) -> None:
        self.device = device

    def execute(self, message: ClientMessage) -> ClientAnswer:
        raise NotImplementedError


class StartLoadingCommandExecutor(DeviceCommandExecutor):
    def __init__(self, device: DeviceController) -> None:
        self.device = device

    def execute(self, message: ClientMessage) -> ClientAnswer:
        raise NotImplementedError


class SelectLoadingCellCommandExecutor(DeviceCommandExecutor):
    def __init__(self, device: DeviceController) -> None:
        self.device = device

    def execute(self, message: ClientMessage) -> ClientAnswer:
        raise NotImplementedError


class CompleteLoadingCommandExecutor(DeviceCommandExecutor):
    def __init__(self, device: DeviceController) -> None:
        self.device = device

    def execute(self, message: ClientMessage) -> ClientAnswer:
        raise NotImplementedError


class CancelLoadingCommandExecutor(DeviceCommandExecutor):
    def __init__(self, device: DeviceController) -> None:
        self.device = device

    def execute(self, message: ClientMessage) -> ClientAnswer:
        raise NotImplementedError


class GetEventsCommandExecutor(DeviceCommandExecutor):
    def __init__(self, journal: EventJournal) -> None:
        self.journal = journal

    def execute(self, message: ClientMessage) -> ClientAnswer:
        raise NotImplementedError


class AcknowledgeEventsCommandExecutor(DeviceCommandExecutor):
    def __init__(self, journal: EventJournal) -> None:
        self.journal = journal

    def execute(self, message: ClientMessage) -> ClientAnswer:
        raise NotImplementedError
