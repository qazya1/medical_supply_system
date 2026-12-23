# Классы устройства

Текстовое представление актуальных SVG. Серые блоки на листах отсылают к определениям на соседних листах.

## 01 · Транспорт и контракты

[01_classes.svg](device/classes/01_classes.svg)

```text
01 · Транспорт и контракты
Python DTO и адаптер Flask. JSON сохраняет wire-имена messageId и clientSessionToken.
ClientMessage
+ message_id: int
+ client_session_token: str | None
+ command: CommandType
+ data: dict | None
+ __init__(message_id, client_session_token, command, data)
ClientAnswer
+ message_id: int
+ result: CommandAnswerCode
+ data: dict | None
+ __init__(message_id, result, data)
«enumeration»
CommandType
LOGIN
CHANGE_PASSWORD
GET_DEVICE_STATE
SET_SCHEDULE
FINISH_SCHEDULE
START_LOADING
SET_DEVICE_TIME
SELECT_LOADING_CELL
COMPLETE_LOADING
CANCEL_LOADING
GET_EVENTS
ACKNOWLEDGE_EVENTS
«enumeration»
CommandAnswerCode
SUCCESS
PASSWORD_CHANGE_REQUIRED
INVALID_CREDENTIALS
INVALID_TOKEN
CONFIRMATION_TIMEOUT
INVALID_MODE
INVALID_DATA
CELL_OPEN
BUSY
ERROR
«abstract»
ClientConnector
+ message_processor:
CommandMessageProcessor
+ message_process_session(request: Request)
-> Response
HTTPClientConnector
+ message_process_session(request: Request) ->
Response
+ parse_message(request: Request) -> ClientMessage |
ClientAnswer
+ make_response(answer: ClientAnswer) -> Response
CommandMessageProcessor
+ device: DeviceController
+ users_manager: UsersManager
+ process_message(message: ClientMessage) ->
ClientAnswer
+ check_authorization(session_token: str | None) -> bool
«ссылка · 02»
DeviceController
«ссылка · 04»
UsersManager
Легенда: сплошная — ассоциация; пунктир — зависимость; треугольник — наследование; чёрный ромб — композиция; пустой — агрегация.
```

## 02 · Управляющее ядро

[02_classes.svg](device/classes/02_classes.svg)

```text
02 · Управляющее ядро
Фабрики по (команда, режим). Общий RLock, временный исполнитель и проверяемый доступ.
0..1
1
0..1
1
DeviceController
+ state_lock: RLock
+ state: DeviceState
+ device: PhysicalDevice
+ memory_driver: MemoryDriver
+ users_manager: UsersManager
+ schedule_manager: ScheduleManager
+ event_journal: EventJournal
+ cells_controller: CellsController
+ cells_loading_controller: CellsLoadingController | None
+ device_timer: DeviceTimer
+ current_command: DeviceCommandExecutor | None
+ command_executor_factories: dict[tuple[CommandType, DeviceState],
Callable[[], DeviceCommandExecutor]]
+ time_synchronized: bool
+ notified_cells: set[int]
+ loading_required_notified: bool
- _storage_failed: bool
- _invalid_execution_clock: bool
+ initialize(factory_login=None, factory_password=None, *,
start_timer=True)
+ shutdown()
+ command_execution(message: ClientMessage) -> ClientAnswer
+ receive_physical_event(event: PhysicalEvent) -> bool
+ can_open_cell(cell_id: int) -> bool
- _execution_ready(due_ids: set[int] | None = None) -> bool
+ on_timer_tick()
+ install_schedule(schedule: Schedule) -> CommandAnswerCode
+ start_loading(schedule_id: int) -> CommandAnswerCode
+ select_loading_cell(schedule_id: int, cell_id: int) -> CommandAnswerCode
+ set_device_time(current_time: datetime) -> CommandAnswerCode
+ complete_loading(schedule_id: int) -> CommandAnswerCode
+ cancel_loading(schedule_id: int) -> CommandAnswerCode
+ finish_schedule(schedule_id: int) -> CommandAnswerCode
+ get_state() -> DeviceStateInfo
+ init_all_from_memory()
+ save_runtime_state(events: list[DeviceEvent])
- _persist_change(events, before=None, previous=None) -> bool
+ create_command_executor(command_type) -> DeviceCommandExecutor
| None
+ release_command()
«enumeration»
DeviceState
IDLE
EXECUTION
LOADING
AWAITING_LOADING
«abstract»
DeviceCommandExecutor
+ execute(message: ClientMessage): ClientAnswer
«data»
DeviceStateInfo
+ mode: DeviceState
+ schedule_id: int | None
+ cells_states: list[CellState]
+ selected_cell_id: int | None
+ loading_opened_cells: list[int] | None
+ time_synchronized: bool
«ссылка · 03»
PhysicalDevice
«ссылка · 04»
UsersManager
«ссылка · 04»
ScheduleManager
«ссылка · 04»
MemoryDriver
«ссылка · 07»
EventJournal
«ссылка · 08»
RLock
«ссылка · 03»
CellsController
«ссылка · 03»
CellsLoadingController
«ссылка · 03»
DeviceTimer
«ссылка · 01»
CommandType
«ссылка · 01»
ClientMessage
«ссылка · 01»
ClientAnswer
«ссылка · 01»
CommandAnswerCode
«ссылка · 04»
DeviceRuntimeState
«ссылка · 03»
PhysicalEvent
«ссылка · 07»
DeviceEvent
«ссылка · 03»
CellOperationResult
«ссылка · 04»
Schedule
«ссылка · 05»
ChangePasswordCommandExecutor
Легенда: сплошная — ассоциация; пунктир — зависимость; треугольник — наследование; чёрный ромб — композиция; пустой — агрегация.
```

## 03 · Физическая модель и таймер

[03_classes.svg](device/classes/03_classes.svg)

```text
03 · Физическая модель и таймер
Допуск до открытия. Разрешение и отказ светятся 1 с, сигнал приёма 2 с.
PhysicalDevice
+ cells_real_states: list[CellState]
- _allow_until: float
- _deny_until: float
- _intake_until: float
+ flashing_allow_led()
+ flashing_disable_led()
+ signal_intake_due()
+ see_allow_led_state() -> bool
+ see_disable_led_state() -> bool
+ see_intake_signal() -> bool
+ is_valid_cell(cell_id: int) -> bool
+ lock_cell(cell_id: int) -> bool
+ unlock_cell(cell_id: int) -> bool
+ lock_all_cells() -> bool
+ get_cell_state(cell_id: int) ->
CellState
+ get_cells_states() -> list[CellState]
+ get_cell_count() -> int
+ simulate_cell_opening(cell_id: int)
-> bool
+ simulate_cell_closing(cell_id: int) ->
bool
+ restore_cell_states(states: list[
CellState])
PhysicalEventsDetector
+ device: DeviceController
+ can_open_cell(cell_id: int) -> bool
+ detect_pushing_button() -> bool
+ detect_opening_unlocked_cell(cell_id:
int) -> bool
+ detect_closing_unlocked_cell(cell_id:
int) -> bool
PhysicalDeviceInterface
+ device: PhysicalDevice
+ detector: PhysicalEventsDetector
+ state_lock: RLock
+ push_button() -> bool
+ see_allow_led_state() -> bool
+ see_disable_led_state() -> bool
+ see_intake_signal() -> bool
+ open_unlocked_cell(cell_id: int) ->
bool
+ close_unlocked_cell(cell_id: int) ->
bool
+ get_cells_states() -> list[CellState]
«enumeration»
PhysicalEventType
BUTTON_PRESSED
OPENED_UNLOCKED_CELL
CLOSED_UNLOCKED_CELL
«data»
PhysicalEvent
+ event: PhysicalEventType
+ cell_id: int | None
+ __init__(event, cell_id)
«enumeration»
CellState
LOCKED
UNLOCKED
OPENED
DeviceTimer
+ on_tick: Callable[[], None] |
None
- _base_time: datetime
- _base_monotonic_time: float
- _has_offset: bool
- _stop_event: Event
- _thread: Thread | None
+ get_time() -> datetime
+ set_time(new_time: datetime)
+ restore_clock(offset: float |
None)
+ get_clock_offset() -> float |
None
+ start()
+ run()
+ stop()
CellsController
+ device: PhysicalDevice
+ cells_states: list[CellState]
+ available_cells: list[int]
+ opened_cells: set[int]
+ selected_cell_id: int | None
+ add_available_cell(cell_id: int) -> bool
+ select_loading_cell(cell_id: int) -> CellOperationResult
+ unlock_selected_cell() -> CellOperationResult
+ unlock_next_available_cell() -> CellOperationResult
+ lock_cell(cell_id: int) -> CellOperationResult
+ unlock_cell(cell_id: int) -> CellOperationResult
+ lock_all_cells() -> CellOperationResult
+ on_cell_opened(cell_id: int, execution: bool) -> bool
+ on_cell_closed(cell_id: int, execution: bool = False) ->
CellOperationResult
+ restore_execution_selection()
+ has_open_cells() -> bool
+ get_cells_states() -> list[CellState]
+ get_selected_cell() -> int | None
+ clear_selection()
+ reset_access()
+ restore_access(available_cells, opened_cells,
selected_cell_id)
+ reconcile_physical_states()
CellsLoadingController
+ cells_was_opened: list[bool]
+ cell_open_register(cell_id: int)
+ get_cells_opened_info() -> list[int]
+ restore_opened_cells(cell_ids: list[
int])
«data»
CellOperationResult
+ success: bool
+ changes: list[tuple[int,
CellState]]
+ error: str | None
+ failed_cell_id: int | None
«ссылка · 08»
RLock
«ссылка · 02»
DeviceController
Легенда: сплошная — ассоциация; пунктир — зависимость; треугольник — наследование; чёрный ромб — композиция; пустой — агрегация.
```

## 04 · Менеджеры и память

[04_classes.svg](device/classes/04_classes.svg)

```text
04 · Менеджеры и память
SQLite: единая транзакция на операцию. Снимок хранит выбор загрузки, выбор EXECUTION выводится из замка.
0..1
1..*
UsersManager
+ memory_driver: MemoryDriver
+ temporary_token_hash: str | None
+ temporary_token_expires_at: float | None
+ login(login: str, password: str) -> tuple[CommandAnswerCode, str | None,
datetime | None]
+ validate_session(token: str) -> bool
+ validate_temporary_token(token: str) -> bool
+ prepare_password_change(password: str) -> dict[str, Any] | None
+ change_password(token: str, credentials: dict[str, Any]) -> tuple[
CommandAnswerCode, str | None, datetime | None]
+ ensure_factory_credentials(login: str | None, password: str | None)
MemoryDriver
+ database_path: str
+ initialize()
+ transaction() -> Iterator[None]
+ read_credentials() -> dict[str, Any] | None
+ write_credentials(credentials: dict[str, Any])
+ read_session_token() -> tuple[str, datetime] | None
+ write_session_token(token_hash: str, expires_at:
datetime)
+ delete_session_token()
+ read_schedule() -> Schedule | None
+ write_schedule(schedule: Schedule)
+ delete_schedule()
+ read_runtime_state() -> DeviceRuntimeState | None
+ write_runtime_state(state: DeviceRuntimeState)
+ append_event(event: DeviceEvent) -> int
+ read_pending_events(limit: int) -> list[DeviceEvent]
+ acknowledge_event(event_id: int)
+ close()
ScheduleManager
+ memory_driver: MemoryDriver
+ cell_count: int
+ schedule: Schedule | None
+ get_schedule() -> Schedule | None
+ set_schedule(schedule: Schedule)
+ finish_schedule(schedule_id: int)
+ validate_schedule(schedule: Schedule) -> bool
+ write_schedule()
+ restore_schedule()
+ get_due_entries(current_time: datetime) -> list[
ScheduleEntry]
Schedule
+ id: int
+ entries: list[ScheduleEntry]
+ __init__(id: int, entries: list[ScheduleEntry])
ScheduleEntry
+ appointment_time: datetime
+ cell_id: int
+ __init__(appointment_time: datetime, cell_id: int)
«data»
DeviceRuntimeState
+ mode: DeviceState
+ schedule_id: int | None
+ available_cells: list[int]
+ opened_cells: list[int]
+ selected_loading_cell_id: int | None
+ loading_opened_cells: list[int]
+ notified_cells: list[int]
+ loading_required_notified: bool
+ time_synchronized: bool
+ clock_offset: float | None
+ physical_cell_states: list[CellState]
«ссылка · 07»
DeviceEvent
«ссылка · 02»
DeviceState
Легенда: сплошная — ассоциация; пунктир — зависимость; треугольник — наследование; чёрный ромб — композиция; пустой — агрегация.
```

## 05 · Исполнители: вход и состояние

[05_classes.svg](device/classes/05_classes.svg)

```text
05 · Исполнители: вход и состояние
Смена пароля — один блокирующий HTTP-запрос; ожидание Event без RLock.
LoginCommandExecutor
+ users_manager: UsersManager
+ cell_count: int
+ __init__(users_manager, cell_count)
+ execute(message: ClientMessage): ClientAnswer
- _login(token, expires_at): ClientAnswer
- _first_login(temporary_token): ClientAnswer
ChangePasswordCommandExecutor
+ users_manager: UsersManager
+ cell_count: int
+ state_lock: RLock
+ hardware_accepted: Event
+ awaiting_confirmation: bool
+ confirmation_deadline: float
+ confirmed_at: float | None
+ temporary_token: str | None
+ pending_credentials: dict[str, Any] | None
+ execute(message: ClientMessage) -> ClientAnswer
+ is_awaiting_confirmation() -> bool
+ ack_hardware_accept()
GetDeviceStateCommandExecutor
+ device: DeviceController
+ __init__(device: DeviceController)
+ execute(message: ClientMessage): ClientAnswer
SetDeviceTimeCommandExecutor
+ device: DeviceController
+ __init__(device: DeviceController)
+ execute(message: ClientMessage): ClientAnswer
«ссылка · 02»
DeviceCommandExecutor
«ссылка · 04»
UsersManager
«ссылка · 08»
RLock
«ссылка · 02»
DeviceController
Легенда: сплошная — ассоциация; пунктир — зависимость; треугольник — наследование; чёрный ромб — композиция; пустой — агрегация.
```

## 06 · Исполнители: расписание и загрузка

[06_classes.svg](device/classes/06_classes.svg)

```text
06 · Исполнители: расписание и загрузка
Фабрика создаёт исполнителя на каждый запрос. SetSchedule строит Schedule из данных команды.
SetScheduleCommandExecutor
+ device: DeviceController
+ __init__(device: DeviceController)
+ execute(message: ClientMessage): ClientAnswer
FinishScheduleCommandExecutor
+ device: DeviceController
+ __init__(device: DeviceController)
+ execute(message: ClientMessage): ClientAnswer
StartLoadingCommandExecutor
+ device: DeviceController
+ __init__(device: DeviceController)
+ execute(message: ClientMessage): ClientAnswer
SelectLoadingCellCommandExecutor
+ device: DeviceController
+ __init__(device: DeviceController)
+ execute(message: ClientMessage): ClientAnswer
CompleteLoadingCommandExecutor
+ device: DeviceController
+ __init__(device: DeviceController)
+ execute(message: ClientMessage): ClientAnswer
CancelLoadingCommandExecutor
+ device: DeviceController
+ __init__(device: DeviceController)
+ execute(message: ClientMessage): ClientAnswer
«ссылка · 02»
DeviceCommandExecutor
«ссылка · 02»
DeviceController
«ссылка · 04»
Schedule
«ссылка · 04»
ScheduleEntry
Легенда: сплошная — ассоциация; пунктир — зависимость; треугольник — наследование; чёрный ромб — композиция; пустой — агрегация.
```

## 07 · Регистрация и получение событий

[07_classes.svg](device/classes/07_classes.svg)

```text
07 · Регистрация и получение событий
HTTP polling: два защищённых исполнителя; события хранятся до прикладного ACK.
«ссылка · 02»
DeviceCommandExecutor
GetEventsCommandExecutor
+ journal: EventJournal
+ __init__(journal)
+ execute(message: ClientMessage): ClientAnswer
AcknowledgeEventsCommandExecutor
+ journal: EventJournal
+ __init__(journal)
+ execute(message: ClientMessage): ClientAnswer
EventJournal
+ memory_driver: MemoryDriver
+ __init__(memory_driver: MemoryDriver)
+ register_event(event: DeviceEvent): int
+ get_pending_events(limit: int): list[DeviceEvent]
+ acknowledge_events(event_ids: list[int])
«data»
DeviceEvent
+ event_id: int | None
+ event_type: DeviceEventType
+ occurred_at: datetime
+ schedule_id: int | None
+ device_mode: DeviceState
+ data: dict | None
«enumeration»
DeviceEventType
CELL_UNLOCKED
CELL_OPENED
CELL_CLOSED
CELL_LOCKED
INTAKE_DUE
LOADING_REQUIRED
DEVICE_ERROR
«ссылка · 02»
DeviceState
«ссылка · 04»
MemoryDriver
Оба запроса проходят CMD и доступны во всех четырёх режимах при действительной сессии. GetEvents не удаляет записи. AcknowledgeEvents удаляет сохранённые event_id идемпотентно. EventJournal вызывает
MemoryDriver.acknowledge_event() для каждого ID в одной транзакции.
Сплошная — ассоциация; пунктир — зависимость; треугольник — наследование. Серые блоки — ссылки на определения.
```

## 08 · Точка сборки и запуска

[08_classes.svg](device/classes/08_classes.svg)

```text
«create»
«create»
«create»
«create»
«create»
«create»
«create»
«create»
«create»
«create»
«create»
«create»
08 · Точка сборки и запуска
create_app собирает Flask. main включает таймер и вызывает shutdown при выходе.
«module»
main.py
+ create_app(database_path, cell_count=7,
factory_login=None, factory_password=None,
*, start_timer=False) -> Flask
+ main()
+ register_client_endpoints(app, connector)
+ register_physical_endpoints(app, interface)
«external»
RLock
«external»
Flask
«ссылка · 04»
MemoryDriver
«ссылка · 03»
PhysicalDevice
«ссылка · 04»
UsersManager
«ссылка · 04»
ScheduleManager
«ссылка · 07»
EventJournal
«ссылка · 02»
DeviceController
«ссылка · 01»
CommandMessageProcessor
«ссылка · 01»
HTTPClientConnector
«ссылка · 03»
PhysicalEventsDetector
«ссылка · 03»
PhysicalDeviceInterface
Легенда: сплошная — ассоциация; пунктир — зависимость; треугольник — наследование; чёрный ромб —
композиция; пустой — агрегация.
```
