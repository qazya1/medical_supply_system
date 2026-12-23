from __future__ import annotations

import json
from abc import ABC, abstractmethod
from datetime import datetime
from typing import Any, Never

from flask import Request, Response, abort, current_app, jsonify

from device.controllers.device_controller import DeviceController
from device.managers.users_manager import UsersManager
from device.models.contracts import (
    ClientAnswer,
    ClientMessage,
    CommandAnswerCode,
    CommandType,
)

_MAX_ID = (1 << 63) - 1
_PUBLIC_COMMANDS = (CommandType.LOGIN, CommandType.CHANGE_PASSWORD)


class ClientConnector(ABC):
    def __init__(self, message_processor: CommandMessageProcessor) -> None:
        self.message_processor = message_processor

    @abstractmethod
    def message_process_session(self, request: Request) -> Response:
        raise NotImplementedError


class HTTPClientConnector(ClientConnector):
    def message_process_session(self, request: Request) -> Response:
        message = self.parse_message(request)
        if isinstance(message, ClientAnswer):
            return self.make_response(message)

        try:
            answer = self.message_processor.process_message(message)
            return self.make_response(answer)
        except Exception as error:
            # Exception text and tracebacks may contain submitted credentials.
            current_app.logger.error(
                "Command processing failed (%s).", type(error).__name__
            )
            abort(500)

    def parse_message(self, request: Request) -> ClientMessage | ClientAnswer:
        charset = request.mimetype_params.get("charset", "utf-8")
        if (
            request.mimetype != "application/json"
            or charset.lower() != "utf-8"
        ):
            abort(415)

        try:
            body = json.loads(
                request.get_data().decode("utf-8"),
                parse_constant=_reject_non_json_number,
            )
        except (ValueError, RecursionError):
            abort(400)

        if not isinstance(body, dict) or not _is_id(body.get("messageId")):
            abort(400)

        message_id = body["messageId"]
        token = body.get("clientSessionToken")
        if token is not None and not isinstance(token, str):
            abort(400)
        if "command" not in body:
            abort(400)

        try:
            command = CommandType(body["command"])
        except (ValueError, TypeError):
            return ClientAnswer(message_id, CommandAnswerCode.INVALID_DATA)

        data = body.get("data")
        if command in _PUBLIC_COMMANDS and token is not None:
            return ClientAnswer(message_id, CommandAnswerCode.INVALID_DATA)
        if not _valid_payload(command, data):
            return ClientAnswer(message_id, CommandAnswerCode.INVALID_DATA)

        return ClientMessage(message_id, token, command, data)

    def make_response(self, answer: ClientAnswer) -> Response:
        return jsonify(
            messageId=answer.message_id,
            result=answer.result.value,
            data=answer.data,
        )


class CommandMessageProcessor:
    def __init__(
        self, device: DeviceController, users_manager: UsersManager
    ) -> None:
        self.device = device
        self.users_manager = users_manager

    def process_message(self, message: ClientMessage) -> ClientAnswer:
        if message.command in _PUBLIC_COMMANDS:
            return self.device.command_execution(message)

        # A concurrent login cannot replace the session between validation
        # and execution. CHANGE_PASSWORD never enters this outer lock.
        with self.device.state_lock:
            if not self.check_authorization(message.client_session_token):
                return ClientAnswer(
                    message.message_id, CommandAnswerCode.INVALID_TOKEN
                )
            return self.device.command_execution(message)

    def check_authorization(self, session_token: str | None) -> bool:
        return (
            session_token is not None
            and self.users_manager.validate_session(session_token)
        )


def _reject_non_json_number(_: str) -> Never:
    raise ValueError("Non-JSON number")


def _is_id(value: Any) -> bool:
    return type(value) is int and 0 < value <= _MAX_ID


def _is_calendar_time(value: Any) -> bool:
    if not isinstance(value, str):
        return False
    try:
        parsed = datetime.fromisoformat(value)
    except ValueError:
        return False
    return (
        parsed.tzinfo is None and parsed.isoformat(timespec="seconds") == value
    )


def _valid_payload(command: CommandType, data: Any) -> bool:
    # Validate wire types here. Current schedule, cell count and business
    # invariants belong to the concrete commands.
    if command == CommandType.GET_DEVICE_STATE:
        return data is None
    if not isinstance(data, dict):
        return False

    match command:
        case CommandType.LOGIN:
            return isinstance(data.get("login"), str) and isinstance(
                data.get("password"), str
            )
        case CommandType.CHANGE_PASSWORD:
            return isinstance(data.get("temporaryToken"), str) and isinstance(
                data.get("newPassword"), str
            )
        case CommandType.SET_DEVICE_TIME:
            return _is_calendar_time(data.get("currentTime"))
        case CommandType.GET_EVENTS:
            limit = data.get("limit")
            return type(limit) is int and 1 <= limit <= 100
        case CommandType.ACKNOWLEDGE_EVENTS:
            ids = data.get("eventIds")
            return (
                isinstance(ids, list)
                and len(ids) <= 100
                and all(map(_is_id, ids))
            )
        case CommandType.SET_SCHEDULE:
            entries = data.get("entries")
            return (
                _is_id(data.get("scheduleId"))
                and isinstance(entries, list)
                and len(entries) > 0
                and all(
                    isinstance(entry, dict)
                    and _is_cell_id(entry.get("cellId"))
                    and _is_calendar_time(entry.get("appointmentTime"))
                    for entry in entries
                )
            )
        case CommandType.SELECT_LOADING_CELL:
            return _is_id(data.get("scheduleId")) and _is_cell_id(
                data.get("cellId")
            )
        case (
            CommandType.FINISH_SCHEDULE
            | CommandType.START_LOADING
            | CommandType.COMPLETE_LOADING
            | CommandType.CANCEL_LOADING
        ):
            return _is_id(data.get("scheduleId"))
        case _:
            return False


def _is_cell_id(value: Any) -> bool:
    return type(value) is int and 0 < value <= (1 << 31) - 1
