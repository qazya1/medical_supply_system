from __future__ import annotations

from abc import ABC, abstractmethod
from typing import TYPE_CHECKING

from device.controllers.device_controller import DeviceController
from device.managers.users_manager import UsersManager
from device.models.contracts import ClientAnswer, ClientMessage

if TYPE_CHECKING:
    from flask import Request, Response


class ClientConnector(ABC):
    def __init__(self, message_processor: CommandMessageProcessor) -> None:
        self.message_processor = message_processor

    @abstractmethod
    def message_process_session(self, request: Request) -> Response:
        raise NotImplementedError


class HTTPClientConnector(ClientConnector):
    def message_process_session(self, request: Request) -> Response:
        raise NotImplementedError

    def parse_message(self, request: Request) -> ClientMessage:
        raise NotImplementedError

    def make_response(self, answer: ClientAnswer) -> Response:
        raise NotImplementedError


class CommandMessageProcessor:
    def __init__(
        self, device: DeviceController, users_manager: UsersManager
    ) -> None:
        self.device = device
        self.users_manager = users_manager

    def process_message(self, message: ClientMessage) -> ClientAnswer:
        raise NotImplementedError

    def check_authorization(self, session_token: str) -> bool:
        raise NotImplementedError
