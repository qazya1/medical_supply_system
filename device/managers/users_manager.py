import logging
from datetime import datetime, timedelta, timezone
from hashlib import pbkdf2_hmac, sha256
from hmac import compare_digest
from secrets import token_bytes, token_hex
from sqlite3 import Error as StorageError
from time import monotonic
from typing import Any

from device.models.contracts import CommandAnswerCode
from device.storage.memory_driver import MemoryDriver

_PASSWORD_ITERATIONS = 600_000
_PASSWORD_ALGORITHM = "PBKDF2-HMAC-SHA256"
_TEMPORARY_TOKEN_TTL = 5 * 60
_SESSION_TTL = timedelta(days=30)

_logger = logging.getLogger(__name__)


class UsersManager:
    def __init__(self, memory_driver: MemoryDriver) -> None:
        self.memory_driver = memory_driver
        self.temporary_token_hash: str | None = None
        self.temporary_token_expires_at: float | None = None

    def login(
        self, login: str, password: str
    ) -> tuple[CommandAnswerCode, str | None, datetime | None]:
        try:
            credentials = self.memory_driver.read_credentials()
            if (
                credentials is None
                or credentials["login"] != login
                or not self._matches_password(password, credentials)
            ):
                return CommandAnswerCode.INVALID_CREDENTIALS, None, None
            if credentials["is_factory"]:
                return (
                    CommandAnswerCode.PASSWORD_CHANGE_REQUIRED,
                    self._create_temporary_token(),
                    None,
                )
            token, expires_at = self._create_session_token()
            return CommandAnswerCode.SUCCESS, token, expires_at
        except StorageError:
            _logger.error("Could not read credentials or save a session.")
            return CommandAnswerCode.ERROR, None, None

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
        if (
            not token.isascii()
            or not token
            or self.temporary_token_hash is None
            or self.temporary_token_expires_at is None
            or monotonic() >= self.temporary_token_expires_at
        ):
            return False
        return compare_digest(
            self.temporary_token_hash, self._token_hash(token)
        )

    def prepare_password_change(self, password: str) -> dict[str, Any] | None:
        credentials = self.memory_driver.read_credentials()
        if (
            credentials is None
            or not credentials["is_factory"]
            or len(password) < 8
            or self._matches_password(password, credentials)
        ):
            return None
        return self.prepare_password(password)

    def prepare_password(self, new_password: str) -> dict[str, Any]:
        salt = token_bytes(16)
        return {
            "salt": salt,
            "password_hash": self._hash_password(new_password, salt),
            "algorithm": _PASSWORD_ALGORITHM,
            "iterations": _PASSWORD_ITERATIONS,
        }

    def change_password(
        self, token: str, credentials: dict[str, Any]
    ) -> tuple[CommandAnswerCode, str | None, datetime | None]:
        if not self.validate_temporary_token(token):
            return CommandAnswerCode.INVALID_TOKEN, None, None
        try:
            with self.memory_driver.transaction():
                previous = self.memory_driver.read_credentials()
                if previous is None or not previous["is_factory"]:
                    return CommandAnswerCode.INVALID_TOKEN, None, None
                if not self.validate_temporary_token(token):
                    return CommandAnswerCode.INVALID_TOKEN, None, None
                self.memory_driver.write_credentials(
                    {
                        **credentials,
                        "login": previous["login"],
                        "is_factory": False,
                    }
                )
                session_token, expires_at = self._create_session_token()
        except StorageError:
            _logger.error("Could not save credentials and session.")
            return CommandAnswerCode.ERROR, None, None

        self._revoke_temporary_token()
        return CommandAnswerCode.SUCCESS, session_token, expires_at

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

    def _matches_password(
        self, password: str, credentials: dict[str, Any]
    ) -> bool:
        iterations = credentials["iterations"]
        if (
            credentials["algorithm"] != _PASSWORD_ALGORITHM
            or iterations < _PASSWORD_ITERATIONS
        ):
            raise ValueError("Unsupported stored password hash parameters.")
        digest = self._hash_password(password, credentials["salt"], iterations)
        return compare_digest(digest, credentials["password_hash"])

    def _hash_password(
        self,
        password: str,
        salt: bytes,
        iterations: int = _PASSWORD_ITERATIONS,
    ) -> bytes:
        return pbkdf2_hmac(
            "sha256", password.encode("utf-8"), salt, iterations
        )

    @staticmethod
    def _token_hash(token: str) -> str:
        return sha256(token.encode("ascii")).hexdigest()

    def _create_session_token(self) -> tuple[str, datetime]:
        token = token_hex(32)
        expires_at = datetime.now(timezone.utc) + _SESSION_TTL
        self.memory_driver.write_session_token(
            self._token_hash(token), expires_at
        )
        return token, expires_at

    def _create_temporary_token(self) -> str:
        token = token_hex(32)
        self.temporary_token_hash = self._token_hash(token)
        self.temporary_token_expires_at = monotonic() + _TEMPORARY_TOKEN_TTL
        return token

    def _revoke_session_token(self) -> None:
        self.memory_driver.delete_session_token()

    def _revoke_temporary_token(self) -> None:
        self.temporary_token_hash = None
        self.temporary_token_expires_at = None
