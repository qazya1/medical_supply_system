"""Device application composition root (stage 1 scaffold)."""

from __future__ import annotations

from typing import TYPE_CHECKING

if TYPE_CHECKING:
    from flask import Flask

    from device.communication.connectors import HTTPClientConnector
    from device.physical.device_interface import PhysicalDeviceInterface


def main() -> None:
    raise NotImplementedError


def register_client_endpoints(
    app: Flask, connector: HTTPClientConnector
) -> None:
    raise NotImplementedError


def register_physical_endpoints(
    app: Flask, interface: PhysicalDeviceInterface
) -> None:
    raise NotImplementedError
