# Классы устройства

Текстовое извлечение из актуальной UML; переносы строк сохранены. Ссылочные блоки и декоративные подписи не повторяются. Для уточнений реализации см. IMPLEMENTATION.md и PROTOCOL.md. Имена Python нормализуются в snake_case; C# — PascalCase.

## 01 · Транспорт и контракты

01 · Транспорт и контракты

Независимые сообщения, проверка сессионной авторизации, адаптер Flask.

```text
ClientMessage
+ messageId: int
+ clientSessionToken: str | None
+ command: CommandType
+ data: dict | None
+ __init__(messageId, clientSessionToken, command, data)
```

```text
ClientAnswer
+ messageId: int
+ result: CommandAnswerCode
+ data: dict | None
+ __init__(messageId, result, data)
```

```text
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
```

```text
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
```

```text
«abstract»
ClientConnector
- messageProcessor: CommandMessageProcessor
+ messageProcessSession(request): response
```

```text
HTTPClientConnector
+ __init__(messageProcessor: CommandMessageProcessor)
+ messageProcessSession(request): response
- parseMessage(request): ClientMessage
- makeResponse(answer: ClientAnswer): response
```

```text
CommandMessageProcessor
- device: DeviceController
- usersManager: UsersManager
+ __init__(device, usersManager)
+ processMessage(message: ClientMessage): ClientAnswer
- checkAuthorization(sessionToken: str): bool
```

## 02 · Управляющее ядро

02 · Управляющее ядро

Фабрики по (тип команды, режим); один выполняющийся экземпляр; общий RLock.

```text
DeviceController
- state: DeviceState
- stateLock: RLock
- device: PhysicalDevice
- currentCommand: DeviceCommandExecutor | None
- commandExecutorFactories: dict[tuple[CommandType, DeviceState],
Callable[[], DeviceCommandExecutor]]
- usersManager: UsersManager
- scheduleManager: ScheduleManager
- cellsController: CellsController
- cellsLoadingController: CellsLoadingController | None
- deviceTimer: DeviceTimer
- memoryDriver: MemoryDriver
- eventJournal: EventJournal
- timeSynchronized: bool
- notifiedCells: set[int]
- loadingRequiredNotified: bool
+ __init__(device, memoryDriver, usersManager,
scheduleManager, eventJournal, stateLock)
+ initialize()
+ shutdown()
+ commandExecution(message: ClientMessage): ClientAnswer
+ receivePhysicalEvent(event: PhysicalEvent)
+ onTimerTick()
+ installSchedule(schedule: Schedule): CommandAnswerCode
+ finishSchedule(scheduleId: int): CommandAnswerCode
+ startLoading(scheduleId: int): CommandAnswerCode
+ completeLoading(scheduleId: int): CommandAnswerCode
+ cancelLoading(scheduleId: int): CommandAnswerCode
+ selectLoadingCell(scheduleId: int, cellId: int): CommandAnswerCode
+ setDeviceTime(currentTime: datetime): CommandAnswerCode
+ getState(): DeviceStateInfo
- createCommandExecutor(commandType): DeviceCommandExecutor | None
- releaseCommand()
- registerCommandExecutorFactories()
- pushingButtonProcessing()
- changeState(newState: DeviceState)
- createLoadingController()
- destroyLoadingController()
- initAllFromMemory()
- saveRuntimeState(events: list[DeviceEvent])
- makeEvent(type, data): DeviceEvent
```

```text
«enumeration»
DeviceState
IDLE
EXECUTION
LOADING
AWAITING_LOADING
```

```text
«abstract»
DeviceCommandExecutor
+ execute(message: ClientMessage): ClientAnswer
```

```text
«data»
DeviceStateInfo
+ mode: DeviceState
+ scheduleId: int | None
+ cellsStates: list[CellState]
+ selectedCellId: int | None
+ loadingOpenedCells: list[int] | None
+ timeSynchronized: bool
```

## 03 · Физическая модель и таймер

03 · Физическая модель и таймер

Замки и физические действия; выбранная ячейка и очередь в CellsController.

```text
PhysicalDevice
- allowLEDstate: bool
- disableLEDstate: bool
- cellsRealStates: list[CellState]
+ __init__(cellCount: int)
+ flashingAllowLED()
+ flashingDisableLED()
+ signalIntakeDue()
+ seeAllowLEDState(): bool
+ seeDisableLEDState(): bool
+ unlockCell(cellId: int): bool
+ lockCell(cellId: int): bool
+ lockAllCells(): bool
+ getCellState(cellId: int): CellState
+ getCellsStates(): list[CellState]
+ getCellCount(): int
+ simulateCellOpening(cellId: int): bool
+ simulateCellClosing(cellId: int): bool
```

```text
PhysicalEventsDetector
- device: DeviceController
+ __init__(device: DeviceController)
+ detectPushingButton()
+ detectOpeningUnlockedCell(cellId: int)
+ detectClosingUnlockedCell(cellId: int)
```

```text
PhysicalDeviceInterface
- device: PhysicalDevice
- detector: PhysicalEventsDetector
- stateLock: RLock
+ __init__(device, detector, stateLock)
+ pushButton()
+ seeAllowLEDState(): bool
+ seeDisableLEDState(): bool
+ openUnlockedCell(cellId: int): bool
+ closeUnlockedCell(cellId: int): bool
+ getCellsStates(): list[CellState]
```

```text
«enumeration»
PhysicalEventType
BUTTON_PRESSED
OPENED_UNLOCKED_CELL
CLOSED_UNLOCKED_CELL
```

```text
«data»
PhysicalEvent
+ event: PhysicalEventType
+ cellId: int | None
+ __init__(event, cellId)
```

```text
«enumeration»
CellState
LOCKED
UNLOCKED
OPENED
```

```text
DeviceTimer
- onTick: Callable[[], None]
- baseTime: datetime
- baseMonotonicTime: float
- stopEvent: Event
- thread: Thread | None
+ __init__(onTick)
+ getTime(): datetime
+ setTime(newTime: datetime)
+ restoreClock(offset: float | None)
+ getClockOffset(): float | None
+ start()
+ run()
+ stop()
```

```text
CellsController
- device: PhysicalDevice
- cellsStates: list[CellState]
- availableCells: list[int]
- openedCells: set[int]
- selectedCellId: int | None
+ __init__(device: PhysicalDevice)
+ addAvailableCell(cellId: int): bool
+ selectLoadingCell(cellId: int): CellOperationResult
+ unlockSelectedCell(): CellOperationResult
+ unlockNextAvailableCell(): CellOperationResult
+ lockCell(cellId: int): CellOperationResult
+ unlockCell(cellId: int): CellOperationResult
+ lockAllCells(): CellOperationResult
+ onCellOpened(cellId: int, execution: bool)
+ onCellClosed(cellId: int): CellOperationResult
+ hasOpenCells(): bool
+ getCellsStates(): list[CellState]
+ getSelectedCell(): int | None
+ clearSelection()
+ resetAccess()
+ restoreAccess(availableCells, openedCells, selectedCellId)
+ reconcilePhysicalStates()
```

```text
CellsLoadingController
- cellsWasOpened: list[bool]
+ __init__(cellCount: int)
+ cellOpenRegister(cellId: int)
+ getCellsOpenedInfo(): list[int]
+ restoreOpenedCells(cellIds: list[int])
```

```text
«data»
CellOperationResult
+ success: bool
+ changes: list[tuple[int, CellState]]
+ error: str | None
```

## 04 · Менеджеры и память

04 · Менеджеры и память

Данные расписания, хеширование, атомарное сохранение снимка и журнала.

```text
UsersManager
- memoryDriver: MemoryDriver
- temporaryTokenHash: str | None
- temporaryTokenExpiresAt: float | None
+ __init__(memoryDriver: MemoryDriver)
+ login(login: str, password: str): tuple[CommandAnswerCode, str | None,
datetime | None]
+ validateSession(token: str): bool
+ validateTemporaryToken(token: str): bool
+ preparePassword(newPassword: str): dict
+ changePassword(token: str, credentials: dict): tuple[CommandAnswerCode,
str | None, datetime | None]
+ ensureFactoryCredentials()
- hashPassword(password: str, salt: bytes): bytes
- createSessionToken(): tuple[str, datetime]
- createTemporaryToken(): str
- revokeSessionToken()
- revokeTemporaryToken()
```

```text
MemoryDriver
- databasePath: str
+ __init__(databasePath: str)
+ transaction(): ContextManager
+ readCredentials(): dict | None
+ writeCredentials(credentials: dict)
+ readSessionToken(): tuple[str, datetime] | None
+ writeSessionToken(tokenHash: str, expiresAt: datetime)
+ deleteSessionToken()
+ readSchedule(): Schedule | None
+ writeSchedule(schedule: Schedule)
+ deleteSchedule()
+ readRuntimeState(): DeviceRuntimeState | None
+ writeRuntimeState(state: DeviceRuntimeState)
+ appendEvent(event: DeviceEvent): int
+ readPendingEvents(limit: int): list[DeviceEvent]
+ acknowledgeEvent(eventId: int)
+ close()
```

```text
ScheduleManager
- memoryDriver: MemoryDriver
- cellCount: int
- schedule: Schedule | None
+ __init__(memoryDriver: MemoryDriver, cellCount: int)
+ getSchedule(): Schedule | None
+ setSchedule(schedule: Schedule)
+ finishSchedule(scheduleId: int)
+ validateSchedule(schedule: Schedule): bool
+ restoreSchedule()
+ getDueEntries(currentTime: datetime): list[ScheduleEntry]
```

```text
Schedule
+ id: int
+ entries: list[ScheduleEntry]
+ __init__(id: int, entries: list[ScheduleEntry])
```

```text
ScheduleEntry
+ appointmentTime: datetime
+ cellId: int
+ __init__(appointmentTime: datetime, cellId: int)
```

```text
«data»
DeviceRuntimeState
+ mode: DeviceState
+ scheduleId: int | None
+ availableCells: list[int]
+ openedCells: list[int]
+ selectedLoadingCellId: int | None
+ loadingOpenedCells: list[int]
+ notifiedCells: list[int]
+ loadingRequiredNotified: bool
+ timeSynchronized: bool
+ clockOffset: float | None
```

## 05 · Исполнители: вход и состояние

05 · Исполнители: вход и состояние

Смена пароля — один блокирующий HTTP-запрос; ожидание Event без RLock.

```text
LoginCommandExecutor
- usersManager: UsersManager
- cellCount: int
+ __init__(usersManager, cellCount)
+ execute(message: ClientMessage): ClientAnswer
- login(token, expiresAt): ClientAnswer
- firstLogin(temporaryToken): ClientAnswer
```

```text
ChangePasswordCommandExecutor
- usersManager: UsersManager
- cellCount: int
- stateLock: RLock
- hardwareAccepted: Event
- awaitingConfirmation: bool
- confirmationDeadline: float
- temporaryToken: str | None
- pendingCredentials: dict | None
+ __init__(usersManager, cellCount, stateLock)
+ execute(message: ClientMessage): ClientAnswer
+ isAwaitingConfirmation(): bool
+ ackHardwareAccept()
- changePassword(token, newPassword): ClientAnswer
```

```text
GetDeviceStateCommandExecutor
- device: DeviceController
+ __init__(device: DeviceController)
+ execute(message: ClientMessage): ClientAnswer
```

```text
SetDeviceTimeCommandExecutor
- device: DeviceController
+ __init__(device: DeviceController)
+ execute(message: ClientMessage): ClientAnswer
```

## 06 · Исполнители: расписание и загрузка

06 · Исполнители: расписание и загрузка

Каждая команда создаёт новый объект; переходы выполняет DeviceController.

```text
SetScheduleCommandExecutor
- device: DeviceController
+ __init__(device: DeviceController)
+ execute(message: ClientMessage): ClientAnswer
```

```text
FinishScheduleCommandExecutor
- device: DeviceController
+ __init__(device: DeviceController)
+ execute(message: ClientMessage): ClientAnswer
```

```text
StartLoadingCommandExecutor
- device: DeviceController
+ __init__(device: DeviceController)
+ execute(message: ClientMessage): ClientAnswer
```

```text
SelectLoadingCellCommandExecutor
- device: DeviceController
+ __init__(device: DeviceController)
+ execute(message: ClientMessage): ClientAnswer
```

```text
CompleteLoadingCommandExecutor
- device: DeviceController
+ __init__(device: DeviceController)
+ execute(message: ClientMessage): ClientAnswer
```

```text
CancelLoadingCommandExecutor
- device: DeviceController
+ __init__(device: DeviceController)
+ execute(message: ClientMessage): ClientAnswer
```

## 07 · Регистрация и доставка событий

07 · Регистрация и получение событий

HTTP polling: два защищённых исполнителя; события хранятся до прикладного ACK.

```text
GetEventsCommandExecutor
- journal: EventJournal
+ __init__(journal)
+ execute(message: ClientMessage): ClientAnswer
```

```text
AcknowledgeEventsCommandExecutor
- journal: EventJournal
+ __init__(journal)
+ execute(message: ClientMessage): ClientAnswer
```

```text
EventJournal
- memoryDriver: MemoryDriver
+ __init__(memoryDriver: MemoryDriver)
+ registerEvent(event: DeviceEvent): int
+ getPendingEvents(limit: int): list[DeviceEvent]
+ acknowledgeEvents(eventIds: list[int])
```

```text
«data»
DeviceEvent
+ eventId: int | None
+ eventType: DeviceEventType
+ occurredAt: datetime
+ scheduleId: int | None
+ deviceMode: DeviceState
+ data: dict | None
```

```text
«enumeration»
DeviceEventType
CELL_UNLOCKED
CELL_OPENED
CELL_CLOSED
CELL_LOCKED
INTAKE_DUE
LOADING_REQUIRED
DEVICE_ERROR
```

Оба запроса проходят CMD и доступны во всех четырёх режимах при действительной сессии. GetEvents не удаляет записи. AcknowledgeEvents подтверждает сохранённые eventId идемпотентно; EventJournal вызывает MemoryDriver.acknowledgeEvent() для каждого ID в одной транзакции.

## 08 · Точка сборки и запуска

08 · Точка сборки и запуска

main.py — модуль сборки. Фоновая отправка HTTP-событий отсутствует.

```text
«module»
main.py
+ main()
+ registerClientEndpoints(app, connector)
+ registerPhysicalEndpoints(app, interface)
```

```text
«external»
RLock
```

```text
«external»
Flask
```
