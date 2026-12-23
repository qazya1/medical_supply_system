from __future__ import annotations

import logging
from datetime import datetime
from sqlite3 import Error as StorageError
from time import monotonic
from threading import Event, RLock
from typing import TYPE_CHECKING, Any

from device.commands.base import DeviceCommandExecutor
from device.managers.event_journal import EventJournal
from device.managers.users_manager import UsersManager
from device.models.contracts import (
    ClientAnswer,
    ClientMessage,
    CommandAnswerCode,
    Schedule,
    ScheduleEntry,
)

if TYPE_CHECKING:
    from device.controllers.device_controller import DeviceController


_CONFIRMATION_TIMEOUT = 30.0
_logger = logging.getLogger(__name__)


class LoginCommandExecutor(DeviceCommandExecutor):
    def __init__(self, users_manager: UsersManager, cell_count: int) -> None:
        self.users_manager = users_manager
        self.cell_count = cell_count

    def execute(self, message: ClientMessage) -> ClientAnswer:
        data = message.data or {}
        login, password = data.get("login"), data.get("password")
        if not isinstance(login, str) or not isinstance(password, str):
            return ClientAnswer(
                message.message_id, CommandAnswerCode.INVALID_DATA
            )
        try:
            result, token, expires_at = self.users_manager.login(
                login, password
            )
        except UnicodeError:
            return ClientAnswer(
                message.message_id, CommandAnswerCode.INVALID_DATA
            )

        if (
            result == CommandAnswerCode.PASSWORD_CHANGE_REQUIRED
            and token is not None
        ):
            return self._first_login(message.message_id, token)
        if result == CommandAnswerCode.SUCCESS:
            return self._login(message.message_id, token, expires_at)
        return ClientAnswer(message.message_id, result)

    def _login(
        self, message_id: int, token: str | None, expires_at: datetime | None
    ) -> ClientAnswer:
        return _session_answer(message_id, token, expires_at, self.cell_count)

    def _first_login(
        self, message_id: int, temporary_token: str
    ) -> ClientAnswer:
        return ClientAnswer(
            message_id,
            CommandAnswerCode.PASSWORD_CHANGE_REQUIRED,
            {
                "token": temporary_token,
                "expiresAt": None,
                "cellCount": None,
            },
        )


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
        self.confirmed_at: float | None = None
        self.temporary_token: str | None = None
        self.pending_credentials: dict[str, Any] | None = None

    def execute(self, message: ClientMessage) -> ClientAnswer:
        data = message.data or {}
        token, password = data.get("temporaryToken"), data.get("newPassword")
        if not isinstance(token, str) or not isinstance(password, str):
            return ClientAnswer(
                message.message_id, CommandAnswerCode.INVALID_DATA
            )

        try:
            with self.state_lock:
                if not self.users_manager.validate_temporary_token(token):
                    return ClientAnswer(
                        message.message_id, CommandAnswerCode.INVALID_TOKEN
                    )
                credentials = self.users_manager.prepare_password_change(
                    password
                )
                if credentials is None:
                    return ClientAnswer(
                        message.message_id, CommandAnswerCode.INVALID_DATA
                    )
                if not self.users_manager.validate_temporary_token(token):
                    return ClientAnswer(
                        message.message_id, CommandAnswerCode.INVALID_TOKEN
                    )

                self.temporary_token = token
                self.pending_credentials = credentials
                self.confirmation_deadline = (
                    monotonic() + _CONFIRMATION_TIMEOUT
                )
                self.awaiting_confirmation = True

            self.hardware_accepted.wait(
                max(0.0, self.confirmation_deadline - monotonic())
            )
            with self.state_lock:
                if (
                    self.confirmed_at is None
                    or self.confirmed_at >= self.confirmation_deadline
                ):
                    return ClientAnswer(
                        message.message_id,
                        CommandAnswerCode.CONFIRMATION_TIMEOUT,
                    )

                result, session_token, expires_at = (
                    self.users_manager.change_password(token, credentials)
                )
                if result == CommandAnswerCode.SUCCESS:
                    return _session_answer(
                        message.message_id,
                        session_token,
                        expires_at,
                        self.cell_count,
                    )
                return ClientAnswer(message.message_id, result)
        except UnicodeError:
            return ClientAnswer(
                message.message_id, CommandAnswerCode.INVALID_DATA
            )
        except StorageError:
            _logger.error("Could not prepare credentials for password change.")
            return ClientAnswer(message.message_id, CommandAnswerCode.ERROR)
        finally:
            with self.state_lock:
                self.awaiting_confirmation = False
                self.confirmation_deadline = 0.0
                self.confirmed_at = None
                self.temporary_token = None
                self.pending_credentials = None
                self.hardware_accepted.clear()

    def is_awaiting_confirmation(self) -> bool:
        return (
            self.awaiting_confirmation
            and self.confirmed_at is None
            and monotonic() < self.confirmation_deadline
        )

    def ack_hardware_accept(self) -> None:
        now = monotonic()
        if (
            self.awaiting_confirmation
            and self.confirmed_at is None
            and now < self.confirmation_deadline
        ):
            self.confirmed_at = now
            self.hardware_accepted.set()


def _session_answer(
    message_id: int,
    token: str | None,
    expires_at: datetime | None,
    cell_count: int,
) -> ClientAnswer:
    if token is None or expires_at is None:
        return ClientAnswer(message_id, CommandAnswerCode.ERROR)

    return ClientAnswer(
        message_id,
        CommandAnswerCode.SUCCESS,
        {
            "token": token,
            "expiresAt": expires_at.isoformat(),
            "cellCount": cell_count,
        },
    )


class GetDeviceStateCommandExecutor(DeviceCommandExecutor):
    def __init__(self, device: DeviceController) -> None:
        self.device = device

    def execute(self, message: ClientMessage) -> ClientAnswer:
        state = self.device.get_state()
        return ClientAnswer(
            message.message_id,
            CommandAnswerCode.SUCCESS,
            {
                "mode": state.mode.value,
                "scheduleId": state.schedule_id,
                "cellsStates": [cell.value for cell in state.cells_states],
                "selectedCellId": state.selected_cell_id,
                "loadingOpenedCells": state.loading_opened_cells,
                "timeSynchronized": state.time_synchronized,
            },
        )


class SetDeviceTimeCommandExecutor(DeviceCommandExecutor):
    def __init__(self, device: DeviceController) -> None:
        self.device = device

    def execute(self, message: ClientMessage) -> ClientAnswer:
        result = self.device.set_device_time(
            datetime.fromisoformat(message.data["currentTime"])
        )
        return ClientAnswer(message.message_id, result)


class SetScheduleCommandExecutor(DeviceCommandExecutor):
    def __init__(self, device: DeviceController) -> None:
        self.device = device

    def execute(self, message: ClientMessage) -> ClientAnswer:
        schedule = Schedule(
            message.data["scheduleId"],
            [
                ScheduleEntry(
                    datetime.fromisoformat(entry["appointmentTime"]),
                    entry["cellId"],
                )
                for entry in message.data["entries"]
            ],
        )
        return ClientAnswer(
            message.message_id, self.device.install_schedule(schedule)
        )


class FinishScheduleCommandExecutor(DeviceCommandExecutor):
    def __init__(self, device: DeviceController) -> None:
        self.device = device

    def execute(self, message: ClientMessage) -> ClientAnswer:
        result = self.device.finish_schedule(message.data["scheduleId"])
        return ClientAnswer(message.message_id, result)


class StartLoadingCommandExecutor(DeviceCommandExecutor):
    def __init__(self, device: DeviceController) -> None:
        self.device = device

    def execute(self, message: ClientMessage) -> ClientAnswer:
        result = self.device.start_loading(message.data["scheduleId"])
        return ClientAnswer(message.message_id, result)


class SelectLoadingCellCommandExecutor(DeviceCommandExecutor):
    def __init__(self, device: DeviceController) -> None:
        self.device = device

    def execute(self, message: ClientMessage) -> ClientAnswer:
        result = self.device.select_loading_cell(
            message.data["scheduleId"], message.data["cellId"]
        )
        return ClientAnswer(message.message_id, result)


class CompleteLoadingCommandExecutor(DeviceCommandExecutor):
    def __init__(self, device: DeviceController) -> None:
        self.device = device

    def execute(self, message: ClientMessage) -> ClientAnswer:
        result = self.device.complete_loading(message.data["scheduleId"])
        return ClientAnswer(message.message_id, result)


class CancelLoadingCommandExecutor(DeviceCommandExecutor):
    def __init__(self, device: DeviceController) -> None:
        self.device = device

    def execute(self, message: ClientMessage) -> ClientAnswer:
        result = self.device.cancel_loading(message.data["scheduleId"])
        return ClientAnswer(message.message_id, result)


class GetEventsCommandExecutor(DeviceCommandExecutor):
    def __init__(self, journal: EventJournal) -> None:
        self.journal = journal

    def execute(self, message: ClientMessage) -> ClientAnswer:
        try:
            events = self.journal.get_pending_events(message.data["limit"])
        except StorageError:
            _logger.error("Could not read the pending event journal.")
            return ClientAnswer(message.message_id, CommandAnswerCode.ERROR)

        return ClientAnswer(
            message.message_id,
            CommandAnswerCode.SUCCESS,
            {
                "events": [
                    {
                        "eventId": event.event_id,
                        "eventType": event.event_type.value,
                        "occurredAt": event.occurred_at.isoformat(
                            timespec="seconds"
                        ),
                        "scheduleId": event.schedule_id,
                        "deviceMode": event.device_mode.value,
                        "data": event.data,
                    }
                    for event in events
                ]
            },
        )


class AcknowledgeEventsCommandExecutor(DeviceCommandExecutor):
    def __init__(self, journal: EventJournal) -> None:
        self.journal = journal

    def execute(self, message: ClientMessage) -> ClientAnswer:
        try:
            self.journal.acknowledge_events(message.data["eventIds"])
        except StorageError:
            _logger.error("Could not acknowledge the event batch.")
            return ClientAnswer(message.message_id, CommandAnswerCode.ERROR)

        return ClientAnswer(message.message_id, CommandAnswerCode.SUCCESS)
