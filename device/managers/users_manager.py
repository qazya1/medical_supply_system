from datetime import datetime
from typing import Any

from device.models.contracts import CommandAnswerCode
from device.storage.memory_driver import MemoryDriver


class UsersManager:
    def __init__(self, memory_driver: MemoryDriver) -> None:
        self.memory_driver = memory_driver
        self.temporary_token_hash: str | None = None
        self.temporary_token_expires_at: float | None = None

    def login(
        self, login: str, password: str
    ) -> tuple[CommandAnswerCode, str | None, datetime | None]:
        raise NotImplementedError

    def validate_session(self, token: str) -> bool:
        raise NotImplementedError

    def validate_temporary_token(self, token: str) -> bool:
        raise NotImplementedError

    def prepare_password(self, new_password: str) -> dict[str, Any]:
        raise NotImplementedError

    def change_password(
        self, token: str, credentials: dict[str, Any]
    ) -> tuple[CommandAnswerCode, str | None, datetime | None]:
        raise NotImplementedError

    def ensure_factory_credentials(self) -> None:
        raise NotImplementedError

    def _hash_password(self, password: str, salt: bytes) -> bytes:
        raise NotImplementedError

    def _create_session_token(self) -> tuple[str, datetime]:
        raise NotImplementedError

    def _create_temporary_token(self) -> str:
        raise NotImplementedError

    def _revoke_session_token(self) -> None:
        raise NotImplementedError

    def _revoke_temporary_token(self) -> None:
        raise NotImplementedError
