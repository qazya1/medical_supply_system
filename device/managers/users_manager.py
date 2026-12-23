from datetime import datetime, timezone
from hashlib import pbkdf2_hmac, sha256
from hmac import compare_digest
from secrets import token_bytes
from typing import Any

from device.models.contracts import CommandAnswerCode
from device.storage.memory_driver import MemoryDriver

_PASSWORD_ITERATIONS = 600_000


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
        if not token:
            return False

        try:
            stored = self.memory_driver.read_session_token()
            if stored is None:
                return False
            token_hash, expires_at = stored
            if expires_at.utcoffset() is None:
                return False
            if expires_at <= datetime.now(timezone.utc):
                return False
            expected_hash = bytes.fromhex(token_hash)
            actual_hash = sha256(token.encode("utf-8")).digest()
        except (ValueError, TypeError, OverflowError):
            return False

        return compare_digest(expected_hash, actual_hash)

    def validate_temporary_token(self, token: str) -> bool:
        raise NotImplementedError

    def prepare_password(self, new_password: str) -> dict[str, Any]:
        salt = token_bytes(16)
        return {
            "salt": salt,
            "password_hash": self._hash_password(new_password, salt),
            "algorithm": "PBKDF2-HMAC-SHA256",
            "iterations": _PASSWORD_ITERATIONS,
        }

    def change_password(
        self, token: str, credentials: dict[str, Any]
    ) -> tuple[CommandAnswerCode, str | None, datetime | None]:
        raise NotImplementedError

    def ensure_factory_credentials(
        self, login: str | None, password: str | None
    ) -> None:
        if self.memory_driver.read_credentials() is not None:
            return
        if (
            self.memory_driver.read_schedule() is not None
            or self.memory_driver.read_runtime_state() is not None
            or self.memory_driver.read_session_token() is not None
        ):
            raise ValueError(
                "Existing device data has no factory or user account."
            )
        if not login or not password:
            raise ValueError("Set factory credentials for the first start.")
        credentials = self.prepare_password(password)
        credentials.update(login=login, is_factory=True)
        self.memory_driver.write_credentials(credentials)

    def _hash_password(self, password: str, salt: bytes) -> bytes:
        return pbkdf2_hmac(
            "sha256", password.encode(), salt, _PASSWORD_ITERATIONS
        )

    def _create_session_token(self) -> tuple[str, datetime]:
        raise NotImplementedError

    def _create_temporary_token(self) -> str:
        raise NotImplementedError

    def _revoke_session_token(self) -> None:
        raise NotImplementedError

    def _revoke_temporary_token(self) -> None:
        raise NotImplementedError
