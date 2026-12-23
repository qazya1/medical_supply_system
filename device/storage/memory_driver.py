from contextlib import AbstractContextManager
from datetime import datetime
from typing import Any

from device.models.contracts import DeviceEvent, DeviceRuntimeState, Schedule


class MemoryDriver:
    def __init__(self, database_path: str) -> None:
        self.database_path = database_path

    def transaction(self) -> AbstractContextManager[None]:
        raise NotImplementedError

    def read_credentials(self) -> dict[str, Any] | None:
        raise NotImplementedError

    def write_credentials(self, credentials: dict[str, Any]) -> None:
        raise NotImplementedError

    def read_session_token(self) -> tuple[str, datetime] | None:
        raise NotImplementedError

    def write_session_token(
        self, token_hash: str, expires_at: datetime
    ) -> None:
        raise NotImplementedError

    def delete_session_token(self) -> None:
        raise NotImplementedError

    def read_schedule(self) -> Schedule | None:
        raise NotImplementedError

    def write_schedule(self, schedule: Schedule) -> None:
        raise NotImplementedError

    def delete_schedule(self) -> None:
        raise NotImplementedError

    def read_runtime_state(self) -> DeviceRuntimeState | None:
        raise NotImplementedError

    def write_runtime_state(self, state: DeviceRuntimeState) -> None:
        raise NotImplementedError

    def append_event(self, event: DeviceEvent) -> int:
        raise NotImplementedError

    def read_pending_events(self, limit: int) -> list[DeviceEvent]:
        raise NotImplementedError

    def acknowledge_event(self, event_id: int) -> None:
        raise NotImplementedError

    def close(self) -> None:
        raise NotImplementedError
