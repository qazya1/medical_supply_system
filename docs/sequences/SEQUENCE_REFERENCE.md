# Диаграммы последовательностей — текстовое представление

Извлечено из SVG. Повтор названий участников в начале — заголовки и нижние подписи линий жизни; порядок и ветвления уточняются по SVG. Нормативные условия — USE_CASES.md, PROTOCOL.md, IMPLEMENTATION.md.

## 00_device_init

```text
Инициализация устройства
Flask · один процесс · общая RLock · восстановление до запуска таймера
main.py
main.py
MemoryDriver
MemoryDriver
PhysicalDevice
PhysicalDevice
UsersManager
UsersManager
ScheduleManager
ScheduleManager
EventJournal
EventJournal
DeviceController
DeviceController
DeviceTimer
DeviceTimer
Flask
Flask
1. Сборка зависимостей
Создать stateLock: RLock
«create»
MemoryDriver(databasePath)
«create» PhysicalDevice(cellCount)
«create» UsersManager(memoryDriver)
«create» ScheduleManager(memoryDriver, cellCount)
«create» EventJournal(memoryDriver)
«create» DeviceController(device, memoryDriver, usersManager, scheduleManager, eventJournal, stateLock)
Создать
CellsController(device);
currentCommand = None
«create»
DeviceTimer(onTimerTick)
registerCommandExecutor
Factories()
main.py создаёт CommandMessageProcessor(deviceController, usersManager), HTTPClientConnector(processor), PhysicalEventsDetector(deviceController), PhysicalDeviceInterface(device, detector, stateLock). Фабрики создают исполнителей только при поступлении команд.
2. Восстановление
initialize()
ensureFactoryCredentials()
readCredentials()
credentials / None
opt
[Первый запуск]
writeCredentials(factoryCredentials)
initAllFromMemory()
restoreSchedule()
readSchedule()
Schedule / None
readRuntimeState()
DeviceRuntimeState / None
alt
[Первый запуск]
IDLE; очередь пуста; часы не
синхронизированы
[Согласованный снимок]
restoreClock(clockOffset)
getCellsStates()
cellsRealStates
Восстановить режим,
очередь, openedCells и
напоминания
CellsController.restoreAccess(...) и reconcilePhysicalStates(); в Loading / AwaitingLoading восстановить CellsLoadingController и сведения об открытиях. Незавершённая
команда и временный токен не восстанавливаются.
[Снимок повреждён или противоречив]
Не начинать исполнение: вернуть ошибку и не запускать интерфейсы. Политика аварийного восстановления пока не определена.
break
[Инициализация не удалась]
Ошибка запуска
start()
Готово
3. Запуск и завершение
registerClientEndpoints(app, connector); registerPhysicalEndpoints(app, physicalInterface)
run(threaded=True, use_reloader=False)
Две группы endpoints; устройство не инициирует сетевую отправку событий. WPF получает их опросом. Сессия проверяется по системному времени.
Завершение работы
shutdown()
stop() — дождаться потока
close()
MedicationSystem  •  сплошная стрелка — вызов; пунктир — результат; ref — ссылка на другую последовательность.
```

## 00_client_init

```text
Инициализация клиентского приложения
Composition Root · WPF — заменяемый модуль UI · одна SQLite-база
App
App
LocalDatabase
LocalDatabase
Хранилища
Хранилища
SessionContext / API
SessionContext / API
Менеджеры Core
Менеджеры Core
MainViewModel / Window
MainViewModel / Window
EventsReceiver
EventsReceiver
1. Сборка приложения
OnStartup() / BuildServices()
«create»
LocalDatabase(databasePath)
InitializeAsync()
Готово
«create» DeviceStorage, ScheduleStorage, TemplateStorage,
EventStorage(database)
«create» SessionContext; HttpApiDeviceClient(session)
«create» AuthenticationManager, ScheduleManager, LoadingManager, DeviceStateManager, StatisticsManager
«create» EventsReceiver(api, eventStorage, auth, deviceState)
«create» MainViewModel; MainWindow(DataContext)
AuthenticationManager.RestoreSessionAsync()
IDeviceStorage.GetSessionAsync()
Session / null
alt
[Сессия отсутствует или истекла]
Clear()
ClearSessionAsync()
ShowLogin()
[Сохранённая сессия не истекла]
Set(session)
ShowSchedule()
StartPolling(): RunAsync(ct)
Сетевую действительность сессии проверяет устройство при запросе. При отсутствии сети локальные функции остаются доступны. При INVALID_TOKEN — аннулировать сессию, остановить опрос и показать вход.
2. Жизненный цикл сессии и завершение
opt
[Успешная авторизация UC-01]
StartPolling(): RunAsync(ct)
Не запускать второй цикл. При выходе / аннулировании сессии остановить прежний цикл; не ожидать завершения текущего polling из самого polling-потока.
StopPollingAsync(): отмена ct и ожидание задачи
Освобождение сетевых ресурсов
OnExit()
MedicationSystem  •  сплошная стрелка — вызов; пунктир — результат; ref — ссылка на другую последовательность.
```

## CMD

```text
Общий механизм выполнения команд
HTTP POST · фабрика по (CommandType, DeviceState) · ровно один окончательный ответ
HttpApiDeviceClient
HttpApiDeviceClient
HTTPClientConnector
HTTPClientConnector
CommandMessage
Processor
CommandMessage
Processor
DeviceController
DeviceController
DeviceCommandExecutor
DeviceCommandExecutor
UsersManager
UsersManager
HTTP POST: ClientMessage
parseMessage(request)
alt
[Некорректный формат]
INVALID_DATA / HTTP error
[Корректное сообщение]
processMessage(message)
Проверка полномочий, выбор фабрики и регистрация currentCommand согласованы под общей stateLock. LOGIN и CHANGE_PASSWORD не требуют сессионного
токена.
opt
[Защищённая команда]
checkAuthorization(session
Token)
validateSession(token)
bool
alt
[Авторизация не пройдена]
INVALID_TOKEN
[Допустима передача команды]
commandExecution(message)
Проверить currentCommand
и ключ (command, state)
alt
[Конфликтующая команда выполняется]
BUSY
[Нет подходящей фабрики]
INVALID_MODE / INVALID_DATA
[Фабрика найдена]
createCommandExecutor
(commandType)
«create» executor;
currentCommand = executor
alt
[Обычная команда]
execute(message) под RLock
ClientAnswer
[CHANGE_PASSWORD]
ref
UC-01B: execute(message); Event.wait() без удержания RLock; завершение под RLock
ClientAnswer
finally: releaseCommand()
ClientAnswer
ClientAnswer
makeResponse(answer)
HTTP response
ParseAnswer(); проверить
MessageId
Повтор запроса после потери ответа не гарантирует повторение прежнего результата. Для изменяющих команд используется сверка GetDeviceState, а не слепой повтор. Сетевой тайм-аут не равен
коду ошибки устройства.
MedicationSystem  •  сплошная стрелка — вызов; пунктир — результат; ref — ссылка на другую последовательность.
```

## UC01A

```text
UC-01 · Вход оператора
Обычный или первый вход · сессионный токен и CellCount сохраняются локально
Оператор
Оператор
LoginViewModel
LoginViewModel
AuthenticationManager
AuthenticationManager
HttpApiDeviceClient
HttpApiDeviceClient
LoginCommandExecutor
LoginCommandExecutor
UsersManager
UsersManager
MemoryDriver
MemoryDriver
IDeviceStorage
IDeviceStorage
MainViewModel / App
MainViewModel / App
Ввести логин и пароль;
LoginCommand
LoginAsync(login, password)
LoginAsync(login, password)
ref
CMD: LOGIN, фабрика создаёт LoginCommandExecutor; обычный сессионный токен не
проверяется
LOGIN (через CMD)
login(login, password)
readCredentials()
credentials
alt
[Неверные учётные данные]
INVALID_CREDENTIALS
ClientAnswer
INVALID_CREDENTIALS
Ошибка входа
Показать ошибку
[Обычный пароль]
createSessionToken()
writeSessionToken(hash,
expiresAt)
SUCCESS(token, expiresAt)
login(token, expiresAt) +
cellCount
ClientAnswer(SUCCESS)
AuthData(token, expiresAt,
cellCount)
SaveSessionAsync(session); SaveCellCountAsync(count)
SessionContext.Set(session)
Успех
ShowSchedule()
StartPolling() — SYS-02
[Заводской пароль]
createTemporaryToken()
PASSWORD_CHANGE
_REQUIRED(token)
firstLogin(temporaryToken)
ClientAnswer
PASSWORD_CHANGE
_REQUIRED(tempToken)
Сохранить временный токен
только в RAM
Требуется смена пароля
ShowChangePassword()
ref
UC-01B: первичная смена пароля
Обычная сессия и количество ячеек сохраняются только после успешной авторизации. Пароли в клиентской БД отсутствуют. После получения сессии: DeviceStateManager.RefreshAsync() при наличии связи.
MedicationSystem  •  сплошная стрелка — вызов; пунктир — результат; ref — ссылка на другую последовательность.
```

## UC01B

```text
UC-01 · Первичная смена пароля
Один HTTP-ответ · аппаратное подтверждение через Event · без универсальной очереди команд
Оператор
Оператор
ChangePasswordView
Model
ChangePasswordView
Model
AuthenticationManager /
API
AuthenticationManager /
API
DeviceController
DeviceController
ChangePasswordCommand
Executor
ChangePasswordCommand
Executor
UsersManager
UsersManager
MemoryDriver
MemoryDriver
PhysicalDeviceInterface /
Detector
PhysicalDeviceInterface /
Detector
IDeviceStorage
IDeviceStorage
loop
[Повтор попытки в пределах срока временного токена]
Ввести новый пароль
IsBusy = true; показать
инструкцию о кнопке
ChangePasswordAsync
(password)
ref
CMD: CHANGE_PASSWORD(tempToken, password); запрос остаётся открытым
CHANGE_PASSWORD через
CMD
execute(message);
currentCommand
зарегистрирован
validateTemporaryToken(token)
bool
alt
[Токен недействителен]
INVALID_TOKEN
[Токен действителен]
preparePassword(new
Password)
Хеш и соль
Под RLock:
awaitingConfirmation = true;
deadline = monotonic +
timeout
par
[Поток HTTP-запроса]
hardwareAccepted.wait
(remainingTime)
Ожидание без общей блокировки; HTTP-тайм-аут клиента длиннее срока подтверждения. Остальные конфликтующие команды получают BUSY.
[Поток физического интерфейса — нажатие в пределах срока]
pushButton()
receivePhysicalEvent(BUTTON_PRESSED) под RLock
pushingButtonProcessing();
проверить
isAwaitingConfirmation() и
дедлайн
ackHardwareAccept() →
Event.set()
Подтверждающее нажатие не разблокирует ячейку. Истёкшее ожидание не перехватывает обычные действия кнопки.
Под RLock: завершить
ожидание
alt
[Подтверждение своевременно и токен действителен]
changePassword(token,
pendingCredentials)
transaction(): writeCredentials;
writeSessionToken
Commit
revokeTemporaryToken()
SUCCESS(token, expiresAt)
SUCCESS(token, expiresAt,
cellCount)
[Тайм-аут / недействительный токен / ошибка записи]
CONFIRMATION_TIMEOUT /
INVALID_TOKEN / ERROR
finally: releaseCommand()
Один окончательный HTTP
response
alt
[SUCCESS]
SaveSessionAsync(session); SaveCellCountAsync(count)
SessionContext.Set(session);
удалить temporaryToken
Успешно
Показать расписание;
App.StartPolling()
[INVALID_TOKEN]
Удалить временный токен
Повторный вход
[TIMEOUT / ERROR / потеря ответа]
Повторить при
действительном токене или
войти заново
Если ответ потерялся после смены пароля — проверить вход с новым паролем, не считать операцию автоматически неуспешной.
MedicationSystem  •  сплошная стрелка — вызов; пунктир — результат; ref — ссылка на другую последовательность.
```

## UC02

```text
UC-02 · Управление расписанием
Только клиент · работа офлайн · отдельные хранилища расписаний, шаблонов и параметров
Оператор
Оператор
ScheduleViewModel
ScheduleViewModel
ScheduleEditorViewModel
ScheduleEditorViewModel
ScheduleManager
ScheduleManager
IScheduleStorage
IScheduleStorage
ITemplateStorage
ITemplateStorage
IDeviceStorage
IDeviceStorage
Открыть расписание
GetCurrentScheduleAsync()
GetCurrentScheduleAsync()
Schedule / null
Расписание
Предполагаемые результаты определяются по событиям (см. UC-05); фактические — поле ActualStatus. Не считать отсутствие полученных событий
доказательством пропуска.
opt
[Уточнить результаты]
Указать Taken / NotTaken /
Unknown
UpdateActualStatusAsync(entryId, status)
UpdateActualStatusAsync(entry
Id, status)
OK
Создать или изменить
расписание
opt
[Предыдущий цикл выполнен]
Предложить уточнить
неизвестные результаты
Уточнение необязательно; сохраняется через UpdateActualStatusAsync().
CreateDraft(sourceId?)
alt
[Новое расписание]
Создать пустой черновик
[Изменение действующего]
GetScheduleAsync(sourceId)
Schedule
Копия с новым id; исходный
план не менять
Draft
opt
[Применить шаблон]
Выбрать шаблон и дату начала
ApplyTemplateAsync(template
Id, startDate)
GetTemplateAsync(templateId)
ScheduleTemplate
Преобразовать
DayOffset/Time в даты;
копировать дозы
Draft
opt
[Удалить сохранённый шаблон]
Подтвердить удаление шаблона
DeleteTemplateAsync(template
Id)
DeleteTemplateAsync(templateId)
OK
loop
[Редактирование пунктов]
Добавить / изменить / удалить / очистить после
подтверждения
ValidateDraftAsync(draft)
GetCellCountAsync()
CellCount
Проверить даты, дозировки,
порядок и число порций
ValidationResult
Сохранить
SaveScheduleAndPlanAsync
(draft)
Повторная валидация;
назначить уникальные CellId
alt
[Данные корректны]
SaveDraftAsync(draft)
OK
Сохранённый черновик
opt
[Сохранить как шаблон]
Ввести название шаблона
SaveTemplateAsync(name,
scheduleId)
SaveTemplateAsync(template)
OK
Вернуться к расписанию
[Ошибка валидации или записи]
Ошибки; редактор остаётся
открыт
Первый приём ≥ now + 5 мин на этапе редактирования; последующие не раньше предыдущих; порция содержит ≥ 1 препарат, число таблеток положительное; число порций ≤ CellCount. Отмена редактирования не изменяет ранее
сохранённое расписание. Шаблон не содержит назначенных ячеек и статусов.
MedicationSystem  •  сплошная стрелка — вызов; пунктир — результат; ref — ссылка на другую последовательность.
```

## SYS02A

```text
SYS-02 · Регистрация событий устройства
Журнал и снимок сохраняются согласованно · без сетевых вызовов
DeviceController
DeviceController
EventJournal
EventJournal
MemoryDriver
MemoryDriver
loop
[Фактические изменения замков / датчиков или временное событие]
makeEvent(type, data)
Фиксировать occurredAt, scheduleId и deviceMode в момент возникновения. eventId
назначается при записи; не переиспользуется после обычного перезапуска. Внутренние
PhysicalEvent не передаются клиенту.
saveRuntimeState(events)
под stateLock
transaction()
writeRuntimeState(state)
loop
[Каждое внешнее событие операции]
registerEvent(event)
appendEvent(event)
eventId; Pending
eventId
alt
[Запись успешна]
commit()
[Ошибка записи]
rollback()
Физические изменения нельзя откатить транзакцией: требуется сверка и обработка
ошибки. Не объявлять неподтверждённое состояние сохранённым.
Журнал остаётся на устройстве до прикладного ACK. Устройство не знает сетевой адрес
WPF и не запускает HTTP sender. Получение событий описано на SYS-02B.
MedicationSystem  •  сплошная стрелка — вызов; пунктир — результат; ref — ссылка на другую последовательность.
```

## SYS02B

```text
SYS-02 · Получение и подтверждение событий
HTTP polling · дедупликация по EventId · ACK после commit SQLite
EventsReceiver
EventsReceiver
IApiDeviceClient
IApiDeviceClient
Executors / CMD
Executors / CMD
EventJournal
EventJournal
MemoryDriver
MemoryDriver
IEventStorage
IEventStorage
DeviceStateManager /
ViewModel
DeviceStateManager /
ViewModel
loop
[Клиент запущен, сессия действительна; один опрос за раз]
PollOnceAsync(ct)
GetEventsAsync(limit)
ref
CMD: GET_EVENTS; проверка сессии; GetEventsCommandExecutor.execute
GET_EVENTS(limit)
alt
[Запрос успешно обработан]
getPendingEvents(limit)
readPendingEvents(limit)
Pending events
DeviceEvent[]
SUCCESS(events)
DeviceReply(events)
alt
[Непустой пакет]
SaveEventsAsync(events)
SQLite: одна транзакция, INSERT без дубликатов по EventId. Метод возвращает только новые записи. Историю вычисляем по исходным событиям; отдельного FK к расписанию нет.
alt
[Commit успешен]
Новые события (возможно пустой список)
opt
[Есть новые записи]
MarkStale(); EventsReceived(newEvents)
ViewModel обновляет UI через Dispatcher; уведомления только для новых записей. События прошлого цикла не перезаписывают текущий snapshot.
AcknowledgeEventsAsync(все
eventIds пакета)
ref
CMD: ACKNOWLEDGE_EVENTS; AcknowledgeEventsCommandExecutor.execute
ACKNOWLEDGE_EVENTS(event
Ids)
alt
[ACK обработан]
acknowledgeEvents(eventIds)
transaction():
acknowledgeEvent(id) для
каждого ID
Commit / already
acknowledged
Success
SUCCESS
SUCCESS
[Ошибка / потеря ответа]
Неподтверждённые записи выдаются снова с теми же EventId; повторный ACK безопасен. Если ACK дошёл, записи уже сохранены на клиенте. При INVALID_TOKEN аннулировать сессию и
остановить polling.
[Ошибка локального сохранения]
Error / rollback
ACK не отправлять; повторить получение позднее.
[Пустой пакет]
ACK не отправлять; ждать следующего интервала.
[Сеть / BUSY / ошибка / INVALID_TOKEN]
Ошибка или код ответа
При INVALID_TOKEN (в том числе в ответе на ACK) вызвать AuthenticationManager.InvalidateSessionAsync() и остановить polling. При временной ошибке повторить позже.
Ожидать interval или отмену
ct
Обычный интервал 2–3 с; при загрузке можно уменьшить до 1 с. Подтверждение всех сохранённых ID, включая дубликаты, обеспечивает повторную доставку без дублирования истории.
MedicationSystem  •  сплошная стрелка — вызов; пунктир — результат; ref — ссылка на другую последовательность.
```

## UC03A

```text
UC-03 · Установка и начало загрузки
Установка расписания активирует новый цикл · синхронизация часов до заполнения
Оператор
Оператор
ScheduleViewModel /
LoadingViewModel
ScheduleViewModel /
LoadingViewModel
LoadingManager
LoadingManager
IScheduleStorage
IScheduleStorage
IApiDeviceClient /
DeviceStateManager
IApiDeviceClient /
DeviceStateManager
DeviceController
DeviceController
ScheduleManager
ScheduleManager
CellsController /
DeviceTimer
CellsController /
DeviceTimer
1. Установить расписание
Отправить подготовленное
расписание
PrepareLoadingAsync(schedule
Id)
GetScheduleAsync(scheduleId)
Schedule
Преобразовать в
DeviceScheduleEntry[]
SetScheduleAsync(scheduleId, entries)
ref
CMD: SetScheduleCommandExecutor.execute → installSchedule(schedule)
installSchedule(schedule)
validateSchedule(schedule)
bool
hasOpenCells()
bool
alt
[Данные ошибочны или открыта ячейка]
INVALID_DATA / CELL_OPEN
[Проверки пройдены]
lockAllCells()
CellOperationResult
alt
[Замки подтверждены]
setSchedule(schedule)
resetAccess()
destroyLoadingController();
сброс напоминаний и
timeSynchronized;
changeState(AWAITING
_LOADING)
ref
SYS-02A: сохранить согласованный снимок и события; расписание в той же транзакции.
Изменения старых замков относятся к прежнему scheduleId.
SUCCESS
[Ошибка блокировки или записи]
Фиксировать фактические изменения и ошибку; не объявлять успех.
ERROR
DeviceReply / транспортная ошибка
alt
[Установка подтверждена]
ActivateScheduleAsync(id,
replacedAt)
OK
[Результат неопределён]
DeviceStateManager.RefreshAsync() → GetDeviceStateAsync()
DeviceStateInfo
Если новый scheduleId подтверждён, локально активировать расписание. Иначе сообщить об ошибке; не отправлять новую
изменяющую команду вслепую.
[Определённая ошибка]
Ошибка установки
break
[Установка не подтверждена]
Показать ошибку / сверить
состояние
ActivateScheduleAsync: предыдущий план Replaced, будущие не начатые порции Cancelled; история и журнал сохраняются. При позднем событии уточнять
историю; не считать отсутствие доставленного события доказательством.
2. Начать или отложить загрузку
Начать загрузку сейчас?
alt
[Отложить]
Расписание активно, устройство AwaitingLoading. При наступлении первого приёма SYS-01 регистрирует LoadingRequired.
[Начать или возобновить]
Начать загрузку
BeginLoadingAsync(scheduleId)
StartLoadingAsync(scheduleId)
ref
CMD: StartLoadingCommandExecutor → startLoading(scheduleId)
startLoading(scheduleId)
hasOpenCells(); lockAllCells(); clearSelection()
Результат
alt
[Режим, scheduleId и замки допустимы]
Создать
CellsLoadingController при
отсутствии; сохранить
прогресс; timeSynchronized
= false;
changeState(LOADING)
ref
SYS-02A: saveRuntimeState(events)
SUCCESS
[Ошибка]
CELL_OPEN / INVALID_MODE /
ERROR
DeviceReply
break
[Не подтверждён Loading]
Ошибка; при
неопределённости
RefreshAsync()
Открыть LoadingView
loop
[Синхронизация до успеха или отмены]
SynchronizeTimeAsync(current
Time)
SetDeviceTimeAsync(currentTime)
ref
CMD: SetDeviceTimeCommandExecutor → setDeviceTime(currentTime)
setDeviceTime(currentTime)
DeviceTimer.setTime(currentTime)
timeSynchronized = true;
сохранить снимок при
успехе
SUCCESS / ERROR
DeviceReply
alt
[Успех]
Продолжить загрузку
[Ошибка или неопределённость]
Сверить DeviceStateInfo и повторить синхронизацию либо отменить загрузку (UC-03C).
ref
UC-03B: заполнение ячеек
MedicationSystem  •  сплошная стрелка — вызов; пунктир — результат; ref — ссылка на другую последовательность.
```

## UC03B

```text
UC-03 · Последовательная загрузка ячеек
Выбор ячейки — CellsController; подтверждение оператора — в клиентской БД
Оператор
Оператор
LoadingViewModel
LoadingViewModel
LoadingManager
LoadingManager
IApiDeviceClient
IApiDeviceClient
DeviceController
DeviceController
CellsController
CellsController
CellsLoadingController
CellsLoadingController
PhysicalDeviceInterface /
Detector
PhysicalDeviceInterface /
Detector
IScheduleStorage
IScheduleStorage
loop
[Пункты расписания: выбор, Далее, Назад, Пропустить]
Выбрать пункт
SelectEntryAsync(entryId)
GetScheduleAsync(scheduleId)
Schedule / cellId
SelectLoadingCellAsync
(scheduleId, cellId)
ref
CMD: SelectLoadingCellCommandExecutor → selectLoadingCell(scheduleId, cellId)
selectLoadingCell(scheduleId,
cellId)
selectLoadingCell(cellId)
CellOperationResult
alt
[Выбор подтверждён]
ref
SYS-02A: saveRuntimeState(events)
SUCCESS
DeviceReply
Инструкция: ячейка, дата,
состав порции
pushButton()
receivePhysicalEvent(BUTTON_PRESSED) под RLock
unlockSelectedCell()
CellOperationResult
ref
SYS-02A: изменения замков и индикатор
opt
[Ячейка действительно разблокирована]
openUnlockedCell(cellId)
receivePhysicalEvent(OPENED_UNLOCKED_CELL)
onCellOpened(cellId,
execution=False)
cellOpenRegister(cellId)
ref
SYS-02A: сохранить CELL_OPENED и прогресс
Поместить порцию; closeUnlockedCell(cellId)
receivePhysicalEvent(CLOSED_UNLOCKED_CELL)
onCellClosed(cellId) →
lockCell(cellId)
CellOperationResult
ref
SYS-02A: CELL_CLOSED и фактические изменения замка
ref
SYS-02B: polling; EventsReceived → пометить snapshot устаревшим,
LoadingViewModel.RefreshAsync()
opt
[Оператор подтверждает заполнение]
Подтвердить / Далее
ConfirmLoadedAsync(entryId)
ConfirmLoadedAsync(entryId)
OK
[Открыта ячейка / ошибка / занято]
CELL_OPEN / ERROR / BUSY
DeviceReply
Закрыть ячейку или
повторить после сверки
Пропуск, назад и выбор пункта — навигация, не подтверждение заполнения. События Loading не являются фактами приёма. При физической ошибке зарегистрировать фактическое состояние и DEVICE_ERROR.
ref
UC-03C: завершение или отмена загрузки
MedicationSystem  •  сплошная стрелка — вызов; пунктир — результат; ref — ссылка на другую последовательность.
```

## UC03C

```text
UC-03 · Завершение загрузки и цикла
Проверка состояния, сохранение прогресса при отмене, явный переход в Idle
Оператор
Оператор
LoadingViewModel /
ScheduleViewModel
LoadingViewModel /
ScheduleViewModel
LoadingManager
LoadingManager
IScheduleStorage
IScheduleStorage
IApiDeviceClient /
DeviceStateManager
IApiDeviceClient /
DeviceStateManager
DeviceController
DeviceController
CellsController
CellsController
ScheduleManager
ScheduleManager
1. Завершение или отмена загрузки
alt
[Оператор завершает загрузку]
Завершить загрузку
GetLoadingProgressAsync
(scheduleId)
RefreshAsync() → GetDeviceStateAsync()
ref
CMD: GetDeviceStateCommandExecutor → getState()
DeviceStateInfo
GetLoadingConfirmationsAsync
(scheduleId)
ConfirmedEntryIds
LoadingProgress
opt
[Не все открытия или подтверждения зарегистрированы]
Подтвердить неполную
загрузку?
break
[Оператор не согласен]
Остаться в Loading, вернуться к UC-03B; CompleteLoading не отправлять.
Подтвердить завершение
CompleteLoadingAsync
(scheduleId, allowIncomplete)
CompleteLoadingAsync(scheduleId)
ref
CMD: CompleteLoadingCommandExecutor → completeLoading(scheduleId)
completeLoading(scheduleId)
Проверить режим,
scheduleId, timeSynchronized
hasOpenCells(); lockAllCells()
CellOperationResult
alt
[Готовность подтверждена]
destroyLoadingController();
changeState(EXECUTION)
ref
SYS-02A: сохранить снимок и события
SUCCESS
[Ошибка / ячейка открыта]
INVALID_MODE / CELL_OPEN /
ERROR
DeviceReply
alt
[Успех]
Устройство готово; состояние
Execution
[Ошибка или потеря ответа]
RefreshAsync() при неопределённости
Показать результат сверки
[Оператор отменяет загрузку]
Отменить
CancelLoadingAsync(schedule
Id)
CancelLoadingAsync(scheduleId)
ref
CMD: CancelLoadingCommandExecutor → cancelLoading(scheduleId)
cancelLoading(scheduleId)
hasOpenCells(); lockAllCells();
clearSelection()
CellOperationResult
alt
[Ячейки закрыты и заблокированы]
changeState(AWAITING
_LOADING); сохранить
CellsLoadingController и
прогресс
ref
SYS-02A: сохранить снимок и события
SUCCESS
[Ячейка открыта / ошибка]
CELL_OPEN / ERROR
DeviceReply
Можно продолжить позднее /
показать ошибку
В БД клиента расписание остаётся Active в обоих режимах. Режим и состояния ячеек хранятся в оперативном DeviceStateManager. При отмене подтверждения загрузки сохраняются.
2. Явное завершение текущего цикла
opt
[Execution или AwaitingLoading; оператор завершает цикл]
Завершить расписание
FinishScheduleAsync(schedule
Id)
FinishScheduleAsync(scheduleId)
ref
CMD: FinishScheduleCommandExecutor → finishSchedule(scheduleId)
finishSchedule(scheduleId)
hasOpenCells(); lockAllCells()
CellOperationResult
alt
[Допустимо завершить]
finishSchedule(scheduleId)
resetAccess()
destroyLoadingController();
changeState(IDLE)
ref
SYS-02A: сохранить снимок и события
SUCCESS
SUCCESS
FinishScheduleAsync(id)
OK
История сохранена; Idle
[Ошибка или потеря ответа]
Ошибка / неопределённость
Результат
RefreshAsync() при неопределённости
Показать результат сверки
MedicationSystem  •  сплошная стрелка — вызов; пунктир — результат; ref — ссылка на другую последовательность.
```

## SYS01

```text
SYS-01 · Автономное исполнение расписания
DeviceTimer — виртуальное время · DeviceController — предметная логика
DeviceTimer
DeviceTimer
DeviceController
DeviceController
ScheduleManager
ScheduleManager
CellsController
CellsController
PhysicalDevice
PhysicalDevice
loop
[Периодически, пока устройство запущено]
onTimerTick()
Захватить stateLock
getTime()
currentTime
alt
[EXECUTION]
getDueEntries(currentTime)
Наступившие пункты в
порядке расписания
loop
[Каждый наступивший пункт]
addAvailableCell(cellId)
bool — новая доступная ячейка
Идемпотентное добавление: новая ячейка вставляется перед ранее открывавшимися; существующая не перемещается.
Физический замок не открывается.
opt
[Ячейка ещё не открывалась и уведомление не сформировано]
signalIntakeDue()
makeEvent(INTAKE_DUE,
cellId); отметить notifiedCells
opt
[Изменилось состояние или сформированы события]
ref
SYS-02A: saveRuntimeState(events) — снимок и журнал в транзакции
[AWAITING_LOADING]
getDueEntries(currentTime)
Наступившие пункты
opt
[Наступил первый приём; loadingRequiredNotified = false]
makeEvent(LOADING
_REQUIRED); отметить
loadingRequiredNotified
ref
SYS-02A: saveRuntimeState(events)
[IDLE или LOADING]
Обычное исполнение расписания отсутствует.
Освободить stateLock
DeviceTimer не содержит расписания и не управляет замками. Запоздалый доступ разрешён. Время следующей порции не меняет приоритет уже выбранной
ячейки. Все уведомления однократны в рамках цикла; получение событий клиентом — SYS-02B.
MedicationSystem  •  сплошная стрелка — вызов; пунктир — результат; ref — ссылка на другую последовательность.
```

## UC04

```text
UC-04 · Получение доступа к порции
Автономно · одна кнопка · циклический выбор доступных ячеек
Получатель
Получатель
PhysicalDeviceInterface
PhysicalDeviceInterface
PhysicalDevice
PhysicalDevice
PhysicalEventsDetector
PhysicalEventsDetector
DeviceController
DeviceController
CellsController
CellsController
1. Предоставить доступ
pushButton()
Захватить общую stateLock
detectPushingButton()
receivePhysicalEvent(BUTTON
_PRESSED)
pushingButtonProcessing()
alt
[Ожидается подтверждение смены пароля]
ref
UC-01B: ackHardwareAccept(); обычное действие не выполняется
[Не Execution / очередь пуста / ячейка открыта]
flashingDisableLED()
[Execution; доступ разрешён]
unlockNextAvailableCell()
Выбрать первую или
следующую по циклу ячейку
opt
[Другая ячейка разблокирована]
lockCell(previousCellId)
bool
alt
[Предыдущая ячейка заблокирована или это не требуется]
opt
[Целевая ещё не разблокирована]
unlockCell(targetCellId)
bool
Обновить состояния и выбор
по подтверждённым
изменениям
CellOperationResult
[Ошибка блокировки предыдущей]
CellOperationResult(false,
changes, error)
alt
[Доступ успешно предоставлен]
ref
SYS-02A: сохранить фактические изменения замков
flashingAllowLED()
[Ошибка замка]
ref
SYS-02A: фактические изменения + DEVICE_ERROR
flashingDisableLED()
Освободить stateLock
2. Открытие и закрытие
openUnlockedCell(cellId)
simulateCellOpening(cellId)
под stateLock
bool
alt
[Открытие подтверждено]
detectOpeningUnlockedCell(cellId)
receivePhysicalEvent(OPENED
_UNLOCKED_CELL)
onCellOpened(cellId,
execution=True)
OPENED; отметить первый
доступ; переместить cellId в
конец
ref
SYS-02A: CELL_OPENED и снимок очереди
[Открытие невозможно]
Действие отклонено
Извлечь порцию;
closeUnlockedCell(cellId)
simulateCellClosing(cellId) под
stateLock
bool
opt
[Закрытие подтверждено]
detectClosingUnlockedCell(cellId)
receivePhysicalEvent(CLOSED
_UNLOCKED_CELL)
onCellClosed(cellId)
lockCell(cellId)
bool
alt
[Замок подтверждён]
LOCKED; сброс выбора к
началу очереди
CellOperationResult(success)
ref
SYS-02A: CELL_CLOSED + CELL_LOCKED
[Ошибка замка]
Сохранить фактическое
состояние UNLOCKED
CellOperationResult(false,
changes, error)
ref
SYS-02A: CELL_CLOSED + DEVICE_ERROR
flashingDisableLED()
Все физические действия и обработка датчиков используют одну RLock. Не меняем порядок очереди простым переключением; при открытии переносим ячейку в конец. Ранее открытые порции
остаются доступны. После первичного открытия всех ячеек сохраняется Execution. Клиент не нужен для выполнения UC-04.
MedicationSystem  •  сплошная стрелка — вызов; пунктир — результат; ref — ссылка на другую последовательность.
```

## UC05

```text
UC-05 · Просмотр истории и статистики
Только клиент · раздельные источники фактических и предполагаемых результатов
Оператор
Оператор
StatisticsViewModel
StatisticsViewModel
StatisticsManager
StatisticsManager
IScheduleStorage
IScheduleStorage
IEventStorage
IEventStorage
Открыть статистику; выбрать
фильтры
loop
[Первый показ / смена фильтров]
GetStatisticsAsync(filter)
ReadHistoryAsync(filter)
Пункты расписаний и
ActualStatus
ReadEventsAsync(scheduleId, cellId) для нужных записей
DeviceEvent[]
Сопоставить по ScheduleId +
CellId; исключить события
Loading
Вычислить первое открытие,
отклонение и повторные
открытия
Исключить будущие и
Cancelled из показателей
исполнения
Сформировать Summary,
Daily, ByMedication, History
StatisticsResult
Показать выбранное
представление
opt
[Оператор выбирает конкретный приём]
Открыть подробности
GetIntakeDetailsAsync(entryId)
GetIntakeEntryAsync(entryId)
ScheduleEntry
ReadEventsAsync(scheduleId, cellId)
События порции
Сформировать IntakeDetails
IntakeDetails
План, факт, время доступа и
журнал
Открытие ячейки подтверждает доступ, а не проглатывание лекарства. Отсутствие событий при неполной доставке не является доказательством пропуска. По
препаратам суммируются плановые таблетки в порциях соответствующего статуса; статистика не хранится в БД.
MedicationSystem  •  сплошная стрелка — вызов; пунктир — результат; ref — ссылка на другую последовательность.
```
