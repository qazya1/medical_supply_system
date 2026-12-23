from pathlib import Path

import pytest


@pytest.fixture
def database_path(tmp_path: Path) -> str:
    return str(tmp_path / "device.db")
