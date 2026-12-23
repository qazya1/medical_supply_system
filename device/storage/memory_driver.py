import json
import sqlite3
from collections.abc import Iterator
from contextlib import closing, contextmanager
from dataclasses import asdict
from datetime import datetime
from threading import local
from typing import Any

from device.models.contracts import (
    CellState,
    DeviceEvent,
    DeviceEventType,
    DeviceRuntimeState,
    DeviceState,
    Schedule,
    ScheduleEntry,
)

_SCHEMA = """
CREATE TABLE IF NOT EXISTS credentials (
    singleton INTEGER PRIMARY KEY CHECK (singleton = 1),
    login TEXT NOT NULL,
    password_hash BLOB NOT NULL,
    salt BLOB NOT NULL,
    algorithm TEXT NOT NULL,
    iterations INTEGER NOT NULL,
    is_factory INTEGER NOT NULL CHECK (is_factory IN (0, 1))
);
CREATE TABLE IF NOT EXISTS session (
    singleton INTEGER PRIMARY KEY CHECK (singleton = 1),
    token_hash TEXT NOT NULL,
    expires_at TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS schedule (
    singleton INTEGER PRIMARY KEY CHECK (singleton = 1),
    id INTEGER NOT NULL CHECK (id > 0),
    entries TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS runtime_state (
    singleton INTEGER PRIMARY KEY CHECK (singleton = 1),
    snapshot TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS events (
    event_id INTEGER PRIMARY KEY AUTOINCREMENT,
    event_type TEXT NOT NULL,
    occurred_at TEXT NOT NULL,
    schedule_id INTEGER,
    device_mode TEXT NOT NULL,
    data TEXT
);
"""


class MemoryDriver:
    def __init__(self, database_path: str) -> None:
        self.database_path = database_path
        self._active = local()
        self._closed = False

    def initialize(self) -> None:
        with self._connection() as connection:
            connection.executescript(_SCHEMA)

    @contextmanager
    def _connection(self) -> Iterator[sqlite3.Connection]:
        if self._closed:
            raise RuntimeError("Device storage is closed.")
        active = getattr(self._active, "connection", None)
        if active is not None:
            yield active
            return
        with closing(sqlite3.connect(self.database_path)) as connection:
            connection.row_factory = sqlite3.Row
            with connection:
                yield connection

    @contextmanager
    def transaction(self) -> Iterator[None]:
        if getattr(self._active, "connection", None) is not None:
            raise RuntimeError("Device storage transactions cannot be nested.")
        with self._connection() as connection:
            connection.execute("BEGIN IMMEDIATE")
            self._active.connection = connection
            try:
                yield
            finally:
                del self._active.connection

    def read_credentials(self) -> dict[str, Any] | None:
        with self._connection() as connection:
            row = connection.execute(
                """SELECT login, password_hash, salt, algorithm, iterations,
                          is_factory FROM credentials WHERE singleton = 1"""
            ).fetchone()
            return dict(row) if row is not None else None

    def write_credentials(self, credentials: dict[str, Any]) -> None:
        with self._connection() as connection:
            connection.execute(
                """INSERT INTO credentials VALUES
                   (1, :login, :password_hash, :salt, :algorithm, :iterations,
                    :is_factory)
                   ON CONFLICT(singleton) DO UPDATE SET
                   login = excluded.login, password_hash = excluded.password_hash,
                   salt = excluded.salt, algorithm = excluded.algorithm,
                   iterations = excluded.iterations,
                   is_factory = excluded.is_factory""",
                credentials,
            )

    def read_session_token(self) -> tuple[str, datetime] | None:
        with self._connection() as connection:
            row = connection.execute(
                "SELECT token_hash, expires_at FROM session WHERE singleton = 1"
            ).fetchone()
            if row is None:
                return None
            return row["token_hash"], datetime.fromisoformat(row["expires_at"])

    def write_session_token(
        self, token_hash: str, expires_at: datetime
    ) -> None:
        with self._connection() as connection:
            connection.execute(
                """INSERT INTO session VALUES (1, ?, ?)
                   ON CONFLICT(singleton) DO UPDATE SET
                   token_hash = excluded.token_hash,
                   expires_at = excluded.expires_at""",
                (token_hash, expires_at.isoformat()),
            )

    def delete_session_token(self) -> None:
        with self._connection() as connection:
            connection.execute("DELETE FROM session WHERE singleton = 1")

    def read_schedule(self) -> Schedule | None:
        with self._connection() as connection:
            row = connection.execute(
                "SELECT id, entries FROM schedule WHERE singleton = 1"
            ).fetchone()
        if row is None:
            return None
        entries = json.loads(row["entries"])
        if not isinstance(entries, list):
            raise ValueError("Invalid stored schedule entries.")
        return Schedule(
            row["id"],
            [
                ScheduleEntry(
                    datetime.fromisoformat(entry["appointment_time"]),
                    entry["cell_id"],
                )
                for entry in entries
            ],
        )

    def write_schedule(self, schedule: Schedule) -> None:
        entries = [
            {
                "appointment_time": entry.appointment_time.isoformat(),
                "cell_id": entry.cell_id,
            }
            for entry in schedule.entries
        ]
        with self._connection() as connection:
            connection.execute(
                """INSERT INTO schedule VALUES (1, ?, ?)
                   ON CONFLICT(singleton) DO UPDATE SET
                   id = excluded.id, entries = excluded.entries""",
                (schedule.id, json.dumps(entries)),
            )

    def delete_schedule(self) -> None:
        with self._connection() as connection:
            connection.execute("DELETE FROM schedule WHERE singleton = 1")

    def read_runtime_state(self) -> DeviceRuntimeState | None:
        with self._connection() as connection:
            row = connection.execute(
                "SELECT snapshot FROM runtime_state WHERE singleton = 1"
            ).fetchone()
        if row is None:
            return None
        data = json.loads(row["snapshot"])
        data["mode"] = DeviceState(data["mode"])
        if not isinstance(data["physical_cell_states"], list):
            raise ValueError("Invalid stored physical cell states.")
        data["physical_cell_states"] = [
            CellState(state) for state in data["physical_cell_states"]
        ]
        return DeviceRuntimeState(**data)

    def write_runtime_state(self, state: DeviceRuntimeState) -> None:
        with self._connection() as connection:
            connection.execute(
                """INSERT INTO runtime_state VALUES (1, ?)
                   ON CONFLICT(singleton) DO UPDATE SET
                   snapshot = excluded.snapshot""",
                (json.dumps(asdict(state)),),
            )

    def append_event(self, event: DeviceEvent) -> int:
        if not isinstance(event.event_type, DeviceEventType):
            raise ValueError("The journal accepts only external device events.")
        if event.occurred_at.tzinfo is not None:
            raise ValueError("Device event time must have no timezone offset.")

        with self._connection() as connection:
            cursor = connection.execute(
                """INSERT INTO events
                   (event_type, occurred_at, schedule_id, device_mode, data)
                   VALUES (?, ?, ?, ?, ?)""",
                (
                    event.event_type.value,
                    event.occurred_at.isoformat(),
                    event.schedule_id,
                    event.device_mode.value,
                    (
                        json.dumps(event.data, allow_nan=False)
                        if event.data is not None
                        else None
                    ),
                ),
            )
            if cursor.lastrowid is None:
                raise RuntimeError("SQLite did not assign an event ID.")
            return cursor.lastrowid

    def read_pending_events(self, limit: int) -> list[DeviceEvent]:
        with self._connection() as connection:
            rows = connection.execute(
                """SELECT event_id, event_type, occurred_at, schedule_id,
                          device_mode, data
                   FROM events ORDER BY event_id LIMIT ?""",
                (limit,),
            ).fetchall()

        return [
            DeviceEvent(
                row["event_id"],
                DeviceEventType(row["event_type"]),
                datetime.fromisoformat(row["occurred_at"]),
                row["schedule_id"],
                DeviceState(row["device_mode"]),
                json.loads(row["data"]) if row["data"] is not None else None,
            )
            for row in rows
        ]

    def acknowledge_event(self, event_id: int) -> None:
        with self._connection() as connection:
            connection.execute(
                "DELETE FROM events WHERE event_id = ?", (event_id,)
            )

    def close(self) -> None:
        self._closed = True
