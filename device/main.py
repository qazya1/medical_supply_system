"""Composition root for the local device simulator."""

import os
from ipaddress import ip_address
from signal import SIGTERM, signal
from threading import RLock
from types import FrameType
from urllib.parse import urlsplit

from flask import Flask, Response, abort, jsonify, render_template, request

from device.communication.connectors import (
    CommandMessageProcessor,
    HTTPClientConnector,
)
from device.controllers.device_controller import DeviceController
from device.managers.event_journal import EventJournal
from device.managers.schedule_manager import ScheduleManager
from device.managers.users_manager import UsersManager
from device.physical.device_interface import PhysicalDeviceInterface
from device.physical.events_detector import PhysicalEventsDetector
from device.physical.physical_device import PhysicalDevice
from device.storage.memory_driver import MemoryDriver


def create_app(
    database_path: str,
    cell_count: int = 7,
    factory_login: str | None = None,
    factory_password: str | None = None,
    *,
    start_timer: bool = False,
) -> Flask:
    if cell_count <= 0:
        raise ValueError("The number of cells must be positive.")
    lock = RLock()
    memory = MemoryDriver(database_path)
    physical = PhysicalDevice(cell_count)
    users = UsersManager(memory)
    controller = DeviceController(
        physical,
        memory,
        users,
        ScheduleManager(memory, cell_count),
        EventJournal(memory),
        lock,
    )
    connector = HTTPClientConnector(CommandMessageProcessor(controller, users))
    interface = PhysicalDeviceInterface(
        physical, PhysicalEventsDetector(controller), lock
    )

    app = Flask(__name__)
    app.extensions["device_controller"] = controller

    @app.errorhandler(NotImplementedError)
    def unavailable(_: NotImplementedError) -> tuple[str, int]:
        return "Operation unavailable at this stage.", 501

    controller.initialize(
        factory_login,
        factory_password,
        start_timer=start_timer,
    )
    try:
        register_client_endpoints(app, connector)
        register_physical_endpoints(app, interface)
    except BaseException:
        controller.shutdown()
        raise
    return app


def register_client_endpoints(
    app: Flask, connector: HTTPClientConnector
) -> None:
    @app.post("/api/command")
    def command() -> Response:
        return connector.message_process_session(request)


def register_physical_endpoints(
    app: Flask, interface: PhysicalDeviceInterface
) -> None:
    def require_local_simulation() -> None:
        host_url = request.host_url
        host = urlsplit(host_url).hostname
        try:
            local_peer = ip_address(request.remote_addr).is_loopback
            local_host = host == "localhost" or ip_address(host).is_loopback
        except ValueError:
            abort(403)

        origin = request.headers.get("Origin")
        if (
            not local_peer
            or not local_host
            or (origin is not None and origin != host_url.rstrip("/"))
        ):
            abort(403)

    @app.get("/simulation")
    def simulation() -> str:
        require_local_simulation()
        return render_template("simulation.html")

    @app.get("/simulation/state")
    def simulation_state() -> Response:
        require_local_simulation()
        with interface.state_lock:
            return jsonify(
                cellsStates=[
                    state.value for state in interface.get_cells_states()
                ],
                allowLed=interface.see_allow_led_state(),
                denyLed=interface.see_disable_led_state(),
                intakeSignal=interface.see_intake_signal(),
            )

    @app.post("/simulation/button")
    def button() -> Response:
        require_local_simulation()
        return Response(status=204 if interface.push_button() else 409)

    @app.post("/simulation/cells/<int:cell_id>/open")
    def open_cell(cell_id: int) -> Response:
        require_local_simulation()
        return Response(
            status=204 if interface.open_unlocked_cell(cell_id) else 409
        )

    @app.post("/simulation/cells/<int:cell_id>/close")
    def close_cell(cell_id: int) -> Response:
        require_local_simulation()
        return Response(
            status=204 if interface.close_unlocked_cell(cell_id) else 409
        )


def _exit_on_signal(_: int, __: FrameType | None) -> None:
    raise SystemExit(0)


def main() -> None:
    port = int(os.getenv("DEVICE_PORT", "5000"))
    signal(SIGTERM, _exit_on_signal)
    app = create_app(
        os.getenv("DEVICE_DATABASE", "device.db"),
        int(os.getenv("DEVICE_CELL_COUNT", "7")),
        os.getenv("DEVICE_FACTORY_LOGIN", "admin"),
        os.getenv("DEVICE_FACTORY_PASSWORD", "1234"),
        start_timer=True,
    )
    try:
        app.run(
            host=os.getenv("DEVICE_HOST", "127.0.0.1"),
            port=port,
            threaded=True,
            use_reloader=False,
        )
    finally:
        app.extensions["device_controller"].shutdown()


if __name__ == "__main__":
    main()
