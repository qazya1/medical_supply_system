from dataclasses import dataclass
from datetime import datetime
from enum import Enum
from typing import Any


class CommandType(str, Enum):
    LOGIN = "LOGIN"
    CHANGE_PASSWORD = "CHANGE_PASSWORD"
    GET_DEVICE_STATE = "GET_DEVICE_STATE"
    SET_SCHEDULE = "SET_SCHEDULE"
    FINISH_SCHEDULE = "FINISH_SCHEDULE"
    START_LOADING = "START_LOADING"
    SET_DEVICE_TIME = "SET_DEVICE_TIME"
    SELECT_LOADING_CELL = "SELECT_LOADING_CELL"
    COMPLETE_LOADING = "COMPLETE_LOADING"
    CANCEL_LOADING = "CANCEL_LOADING"
    GET_EVENTS = "GET_EVENTS"
    ACKNOWLEDGE_EVENTS = "ACKNOWLEDGE_EVENTS"


class CommandAnswerCode(str, Enum):
    SUCCESS = "SUCCESS"
    PASSWORD_CHANGE_REQUIRED = "PASSWORD_CHANGE_REQUIRED"
    INVALID_CREDENTIALS = "INVALID_CREDENTIALS"
    INVALID_TOKEN = "INVALID_TOKEN"
    CONFIRMATION_TIMEOUT = "CONFIRMATION_TIMEOUT"
    INVALID_MODE = "INVALID_MODE"
    INVALID_DATA = "INVALID_DATA"
    CELL_OPEN = "CELL_OPEN"
    BUSY = "BUSY"
    ERROR = "ERROR"


class DeviceState(str, Enum):
    IDLE = "IDLE"
    EXECUTION = "EXECUTION"
    LOADING = "LOADING"
    AWAITING_LOADING = "AWAITING_LOADING"


class CellState(str, Enum):
    LOCKED = "LOCKED"
    UNLOCKED = "UNLOCKED"
    OPENED = "OPENED"


class PhysicalEventType(str, Enum):
    BUTTON_PRESSED = "BUTTON_PRESSED"
    OPENED_UNLOCKED_CELL = "OPENED_UNLOCKED_CELL"
    CLOSED_UNLOCKED_CELL = "CLOSED_UNLOCKED_CELL"


class DeviceEventType(str, Enum):
    CELL_UNLOCKED = "CELL_UNLOCKED"
    CELL_OPENED = "CELL_OPENED"
    CELL_CLOSED = "CELL_CLOSED"
    CELL_LOCKED = "CELL_LOCKED"
    INTAKE_DUE = "INTAKE_DUE"
    LOADING_REQUIRED = "LOADING_REQUIRED"
    DEVICE_ERROR = "DEVICE_ERROR"


@dataclass
class ClientMessage:
    message_id: int
    client_session_token: str | None
    command: CommandType
    data: dict[str, Any] | None


@dataclass
class ClientAnswer:
    message_id: int
    result: CommandAnswerCode
    data: dict[str, Any] | None = None


@dataclass
class ScheduleEntry:
    appointment_time: datetime
    cell_id: int


@dataclass
class Schedule:
    id: int
    entries: list[ScheduleEntry]


@dataclass
class PhysicalEvent:
    event: PhysicalEventType
    cell_id: int | None = None


@dataclass
class DeviceStateInfo:
    mode: DeviceState
    schedule_id: int | None
    cells_states: list[CellState]
    selected_cell_id: int | None
    loading_opened_cells: list[int] | None
    time_synchronized: bool


@dataclass
class DeviceEvent:
    event_id: int | None
    event_type: DeviceEventType
    occurred_at: datetime
    schedule_id: int | None
    device_mode: DeviceState
    data: dict[str, Any] | None


@dataclass
class CellOperationResult:
    success: bool
    changes: list[tuple[int, CellState]]
    error: str | None = None
    failed_cell_id: int | None = None


@dataclass
class DeviceRuntimeState:
    mode: DeviceState
    schedule_id: int | None
    available_cells: list[int]
    opened_cells: list[int]
    selected_loading_cell_id: int | None
    loading_opened_cells: list[int]
    notified_cells: list[int]
    loading_required_notified: bool
    time_synchronized: bool
    clock_offset: float | None
    physical_cell_states: list[CellState]
