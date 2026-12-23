# Классы клиента

Текстовое извлечение из актуальной UML; переносы строк сохранены. Ссылочные блоки и декоративные подписи не повторяются. Для уточнений реализации см. IMPLEMENTATION.md и PROTOCOL.md. Имена Python нормализуются в snake_case; C# — PascalCase.

## 01 · Архитектура клиента

01 · Архитектура клиента

Модульный пользовательский интерфейс: Core не зависит от технологии представления или инфраструктуры.

• WPF — самостоятельный модуль UI. Его можно заменить без изменения прикладных менеджеров Core.
• App (composition root) создаёт реализации портов, менеджеры и ViewModel.
• Core объявляет интерфейсы; Infrastructure реализует транспорт и локальное хранение.
• Flask — отдельный процесс устройства; polling инициирует клиент.

```text
«package · UI module»
Client.Wpf

Views · ViewModels · App
Заменяемый модуль представления
```

```text
«package»
Client.Infrastructure

HTTP · SQLite
Реализации портов хранения
```

```text
«package»
Client.Core

Domain · Application · Ports
Прикладные менеджеры и контракты
```

```text
«external»
Flask device

12 commands · 7 event types
```

## 02 · Авторизация и сессия

02 · Авторизация и сессия

UC-01 · непрозрачный токен, временный токен только в RAM, защищённое хранение сессии.

```text
AuthenticationManager

- api: IApiDeviceClient
- deviceStorage: IDeviceStorage
- session: SessionContext
- temporaryToken: string?

+ LoginAsync(login, password): Task<AuthResult>
+ ChangePasswordAsync(password): Task<AuthResult>
+ RestoreSessionAsync(): Task<AuthResult>
+ InvalidateSessionAsync(): Task
+ LogoutAsync(): Task
```

```text
SessionContext

- current: Session?

+ Current: Session? { get; }
+ Set(session: Session)
+ Clear()
+ SessionChanged: event
```

```text
«record»
Session

+ Login: string
+ Token: string
+ ExpiresAt: DateTimeOffset
```

```text
«record»
AuthResult

+ Code: CommandAnswerCode
+ CellCount: int?
+ PasswordChangeRequired: bool
```

• Первичный вход: временный токен в RAM; обычная сессия сохраняется через IDeviceStorage только после успешной смены пароля.
• ChangePasswordAsync ожидает единственный HTTP-ответ; инструкция о кнопке и тайм-аут отображаются в UI.
• Пароль не хранится. DeviceStorage отвечает за защищённое хранение токена и локальное сохранение CellCount.

## 03 · Протокол взаимодействия

03 · Протокол взаимодействия

12 команд устройства. Core использует типизированный API, а JSON остаётся в Infrastructure.

```text
«interface»
IApiDeviceClient

+ LoginAsync(login, password): Task<DeviceReply<AuthData>>
+ ChangePasswordAsync(tempToken, password): Task<DeviceReply<AuthData>>
+ GetDeviceStateAsync(): Task<DeviceReply<DeviceStateInfo>>
+ SetScheduleAsync(scheduleId, entries): Task<DeviceReply>
+ FinishScheduleAsync(scheduleId): Task<DeviceReply>
+ StartLoadingAsync(scheduleId): Task<DeviceReply>
+ SetDeviceTimeAsync(currentTime): Task<DeviceReply>
+ SelectLoadingCellAsync(scheduleId, cellId): Task<DeviceReply>
+ CompleteLoadingAsync(scheduleId): Task<DeviceReply>
+ CancelLoadingAsync(scheduleId): Task<DeviceReply>
+ GetEventsAsync(limit): Task<DeviceReply<IReadOnlyList<DeviceEvent>>>
+ AcknowledgeEventsAsync(eventIds): Task<DeviceReply>
```

```text
HttpApiDeviceClient

- httpClient: HttpClient
- session: SessionContext
- nextMessageId: long

+ «implements all IApiDeviceClient methods»
- SendAsync(command, data, token): Task<ClientAnswer>
- ParseAnswer<T>(answer): DeviceReply<T>
```

```text
«record»
DeviceReply<T>

+ Code: CommandAnswerCode
+ Data: T?
```

```text
«record»
AuthData

+ Token: string?
+ ExpiresAt: DateTimeOffset?
+ CellCount: int?
```

```text
«wire DTO»
ClientMessage

+ MessageId: long
+ ClientSessionToken: string?
+ Command: CommandType
+ Data: JsonElement?
```

```text
«wire DTO»
ClientAnswer

+ MessageId: long
+ Result: CommandAnswerCode
+ Data: JsonElement?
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

• В сигнатурах async подразумевается CancellationToken; DeviceReply без T — результат без данных. Сетевые ошибки отличны от кодов устройства.
• Wire DTO: имена и значения полей преобразуются в актуальный JSON устройства. CHANGE_PASSWORD передаёт временный токен в data, не как сессионный.
• HTTP-адаптер подставляет сессионный токен из SessionContext, проверяет messageId ответа; MQTT сможет реализовать тот же IApiDeviceClient.

## 04 · Расписания и предметная модель

04 · Расписания и предметная модель

UC-02 · локальное редактирование, шаблоны, дозы и фактические статусы.

```text
ScheduleManager

- scheduleStorage: IScheduleStorage
- templateStorage: ITemplateStorage
- deviceStorage: IDeviceStorage

+ GetCurrentScheduleAsync(): Task<Schedule?>
+ GetDraftAsync(): Task<Schedule?>
+ CreateDraft(sourceId?): Task<Schedule>
+ ValidateDraftAsync(draft): Task<ValidationResult>
+ SaveScheduleAndPlanAsync(draft): Task<long>
+ UpdateActualStatusAsync(entryId, status): Task
+ ApplyTemplateAsync(templateId, startDate): Task<Schedule>
+ SaveTemplateAsync(name, scheduleId): Task
+ DeleteTemplateAsync(templateId): Task
```

```text
«entity»
Schedule

+ Id: long
+ Status: ScheduleLifecycle
+ Entries: List<ScheduleEntry>
```

```text
«entity»
ScheduleEntry

+ Id: long
+ ScheduleId: long
+ AppointmentTime: DateTime
+ CellId: int?
+ Doses: List<MedicationDose>
+ ActualStatus: ActualIntakeStatus
```

```text
«value object»
MedicationDose

+ Name: string
+ TabletCount: int
```

```text
«entity»
ScheduleTemplate

+ Id: long
+ Name: string
+ Entries: List<TemplateEntry>
```

```text
«value object»
TemplateEntry

+ DayOffset: int
+ Time: TimeOnly
+ Doses: List<MedicationDose>
```

```text
«enumeration»
ActualIntakeStatus

Unknown
Taken
NotTaken
Cancelled
```

```text
«enumeration»
ScheduleLifecycle

Draft
Active
Finished
Replaced
```

• Один пункт — одна порция; первая дата ≥ now + 5 мин на этапе редактирования; число пунктов ≤ локально сохранённому CellCount.
• Черновик не меняет активный план. При сохранении присваиваются уникальные cellId и новый scheduleId; шаблоны не содержат статусов или
ячеек.
• MedicationDose — значение: при применении шаблона создаются копии, а не общие экземпляры. ValidationResult — простой список ошибок (детали
не показаны).

## 05 · Установка и загрузка

05 · Установка и загрузка

UC-03 · команды устройства, восстановление после потери ответа и наблюдаемое состояние.

```text
LoadingManager

- api: IApiDeviceClient
- scheduleStorage: IScheduleStorage
- deviceState: DeviceStateManager

+ PrepareLoadingAsync(scheduleId): Task<OperationResult>
+ BeginLoadingAsync(scheduleId): Task<OperationResult>
+ SynchronizeTimeAsync(currentTime): Task<OperationResult>
+ SelectEntryAsync(entryId): Task<OperationResult>
+ ConfirmLoadedAsync(entryId): Task
+ GetLoadingProgressAsync(scheduleId): Task<LoadingProgress>
+ CompleteLoadingAsync(scheduleId, allowIncomplete): Task<OperationResult>
+ CancelLoadingAsync(scheduleId): Task<OperationResult>
+ FinishScheduleAsync(scheduleId): Task<OperationResult>
```

```text
DeviceStateManager

- api: IApiDeviceClient
- snapshot: DeviceStateInfo?
- isStale: bool

+ Snapshot: DeviceStateInfo? { get; }
+ IsStale: bool { get; }
+ RefreshAsync(): Task<DeviceReply<DeviceStateInfo>>
+ MarkStale()
+ StateChanged: event
```

```text
«record»
DeviceStateInfo

+ Mode: DeviceState
+ ScheduleId: long?
+ CellsStates: IReadOnlyList<CellState>
+ SelectedCellId: int?
+ LoadingOpenedCells: IReadOnlyList<int>?
+ TimeSynchronized: bool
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
«enumeration»
CellState

LOCKED
UNLOCKED
OPENED
```

```text
«record»
DeviceScheduleEntry

+ CellId: int
+ AppointmentTime: DateTime
```

```text
«record»
LoadingProgress

+ ScheduleId: long
+ SelectedCellId: int?
+ OpenedCellIds: IReadOnlyList<int>
+ ConfirmedEntryIds: IReadOnlyList<long>
+ TimeSynchronized: bool
```

```text
«record»
OperationResult

+ Code: CommandAnswerCode?
+ IsSuccess: bool
+ IsStateUncertain: bool
+ Error: string?
```

• SetSchedule передаёт только id и пары cellId / appointmentTime. Локальная активация — после подтверждения устройства; отменённые будущие порции старого плана сохраняются в истории.
• При неопределённом результате GetDeviceState используется для сверки; повторно изменяющая команда не отправляется вслепую. Snapshot помечается устаревшим при потере связи или новом событии.
• BeginLoading → SetDeviceTime → выбор ячейки → CompleteLoading. AllowIncomplete — подтверждение оператора в клиенте; устройство проверяет режим, часы и замки.

## 06 · Получение событий

06 · Получение событий

SYS-02 · polling выполняется в клиенте, после локального commit отправляется ACK.

```text
EventsReceiver

- api: IApiDeviceClient
- eventStorage: IEventStorage
- auth: AuthenticationManager
- deviceState: DeviceStateManager
- interval: TimeSpan

+ RunAsync(ct: CancellationToken): Task
+ SetInterval(interval: TimeSpan)
+ EventsReceived: event IReadOnlyList<DeviceEvent>
- PollOnceAsync(ct): Task
```

```text
«record»
DeviceEvent

+ EventId: long
+ EventType: DeviceEventType
+ OccurredAt: DateTime
+ ScheduleId: long?
+ DeviceMode: DeviceState
+ CellId: int?
+ ErrorCode: string?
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

• RunAsync: один опрос за раз; GetEvents → транзакция сохранения (дедупликация по eventId) → AcknowledgeEvents для всех сохранённых ID.
• EventsReceived публикуется только для новых записей после commit. Повторный пакет безопасен; ACK не отправляется при ошибке записи.
• BUSY / сеть: повторить позже; INVALID_TOKEN: остановить polling и аннулировать сессию. При загрузке интервал можно уменьшить.
• DeviceEvent.CellId и ErrorCode извлекаются из wire data; mode и scheduleId относятся к моменту события. События прошлого цикла не перезаписывают текущий snapshot.

## 07 · История и статистика

07 · История и статистика

UC-05 · исключительно локальные данные; факты доступа отделены от подтверждённого приёма.

```text
StatisticsManager

- scheduleStorage: IScheduleStorage
- eventStorage: IEventStorage

+ GetStatisticsAsync(filter): Task<StatisticsResult>
+ GetIntakeDetailsAsync(entryId): Task<IntakeDetails>
```

```text
«record»
StatisticsFilter

+ From: DateTime?
+ To: DateTime?
+ ScheduleId: long?
+ MedicationName: string?
```

```text
«record»
StatisticsResult

+ Summary: IntakeTotals
+ Daily: IReadOnlyList<DailyStats>
+ ByMedication: IReadOnlyList<MedicationStats>
+ History: IReadOnlyList<IntakeDetails>
```

```text
«record»
IntakeDetails

+ Entry: ScheduleEntry
+ ScheduleId: long
+ FirstOpenedAt: DateTime?
+ Deviation: TimeSpan?
+ AccessEvidence: AccessEvidence
+ Events: IReadOnlyList<DeviceEvent>
```

```text
«enumeration»
AccessEvidence

AccessRegistered
NoOpeningRegistered
Unknown
```

• Расчёт на основе scheduleId + cellId и событий Execution. Первое открытие — свидетельство доступа, не приёма лекарства.
• Учитываются подтверждённые оператором статусы; будущие и отменённые пункты исключаются из показателей исполнения.
Отсутствие открытия не доказывает пропуск.
• IntakeTotals, DailyStats, MedicationStats — вспомогательные DTO статистических представлений; поля будут уточнены при
проектировании экрана.

## 08 · Локальное хранение

08 · Локальное хранение

Четыре специализированных порта Core, четыре реализации Infrastructure и одна общая SQLite БД.

• Все реализации используют один LocalDatabase. Соединения открываются на операцию; общая транзакция — для связанных изменений.
• DeviceStorage хранит сессию (токен в защищённом виде) и CellCount; конкретный механизм защиты — деталь реализации.
• SaveEventsAsync: пакет и связанные изменения сохраняются атомарно; уникальный индекс eventId; возвращаются только новые записи.
• ActivateScheduleAsync: активация нового плана и завершение старого в одной транзакции. История и подтверждения оператора сохраняются.

```text
«interface · Core»
IDeviceStorage

+ SaveSessionAsync(session): Task
+ GetSessionAsync(): Task<Session?>
+ ClearSessionAsync(): Task
+ GetCellCountAsync(): Task<int?>
+ SaveCellCountAsync(count): Task
```

```text
«Infrastructure»
DeviceStorage

- database: LocalDatabase

+ «implements IDeviceStorage»
- ProtectToken(token): byte[]
- UnprotectToken(data): string
```

```text
«interface · Core»
IScheduleStorage

+ GetCurrentScheduleAsync(): Task<Schedule?>
+ GetDraftAsync(): Task<Schedule?>
+ GetScheduleAsync(id): Task<Schedule?>
+ SaveDraftAsync(draft): Task<long>
+ ActivateScheduleAsync(id, replacedAt): Task
+ FinishScheduleAsync(id): Task
+ UpdateActualStatusAsync(entryId, status): Task
+ ConfirmLoadedAsync(entryId): Task
+ GetLoadingConfirmationsAsync(id): Task<IReadOnlyList<long>>
+ ReadHistoryAsync(filter): Task<IReadOnlyList<ScheduleEntry>>
+ GetIntakeEntryAsync(entryId): Task<ScheduleEntry?>
```

```text
«Infrastructure»
ScheduleStorage

- database: LocalDatabase

+ «implements IScheduleStorage»
```

```text
«interface · Core»
ITemplateStorage

+ GetTemplateAsync(id): Task<ScheduleTemplate?>
+ GetTemplatesAsync():
  Task<IReadOnlyList<ScheduleTemplate>>
+ SaveTemplateAsync(template): Task
+ DeleteTemplateAsync(id): Task
```

```text
«Infrastructure»
TemplateStorage

- database: LocalDatabase

+ «implements ITemplateStorage»
```

```text
«interface · Core»
IEventStorage

+ SaveEventsAsync(events):
  Task<IReadOnlyList<DeviceEvent>>
+ ReadEventsAsync(scheduleId, cellId):
  Task<IReadOnlyList<DeviceEvent>>
```

```text
«Infrastructure»
EventStorage

- database: LocalDatabase

+ «implements IEventStorage»
```

```text
«Infrastructure»
LocalDatabase

- databasePath: string

+ InitializeAsync(): Task
+ OpenConnection(): SqliteConnection
```

## 09 · WPF: запуск, навигация и вход

09 · WPF: запуск, навигация и вход

MVVM · App собирает зависимости, MainViewModel управляет навигацией, View отображает данные.

```text
«WPF · composition root»
App

- pollingCancellation: CancellationTokenSource?
- pollingTask: Task?

+ OnStartup(e)
+ OnExit(e)
- BuildServices()
- StartPolling()
- StopPollingAsync(): Task
```

```text
«WPF View»
MainWindow

+ DataContext: MainViewModel
```

```text
MainViewModel

+ CurrentViewModel: ViewModelBase
- auth: AuthenticationManager

+ ShowLogin()
+ ShowChangePassword()
+ ShowSchedule()
+ ShowLoading()
+ ShowStatistics()
+ NavigateTo(viewModel)
```

```text
«abstract»
ViewModelBase

+ PropertyChanged: event

# OnPropertyChanged(name)
```

```text
«WPF View»
LoginView

+ DataContext: LoginViewModel
```

```text
«WPF View»
ChangePasswordView

+ DataContext: ChangePasswordViewModel
```

```text
LoginViewModel

+ Login: string
+ Error: string?
+ IsBusy: bool
+ LoginCommand: ICommand

- LoginAsync(password): Task
```

```text
ChangePasswordViewModel

+ IsBusy: bool
+ Instruction: string
+ ChangePasswordCommand: ICommand

- ChangePasswordAsync(password): Task
```

• App создаёт LocalDatabase, DeviceStorage, ScheduleStorage, TemplateStorage, EventStorage и IApiDeviceClient, затем менеджеры Core и ViewModel.
• MainWindow отображает CurrentViewModel через DataTemplates. MainViewModel переключает экраны; LoginViewModel и ChangePasswordViewModel передают результат
навигации.
• App управляет polling по жизненному циклу сессии: отменяет цикл при выходе, не ожидает завершения этого же цикла из его собственного обработчика.
• ICommand и INotifyPropertyChanged относятся только к представлению. Core не вызывает Dispatcher или MessageBox.

## 10 · WPF: рабочие экраны

10 · WPF: рабочие экраны

MVVM · тонкие ViewModel используют менеджеры Core; Views связываются через DataContext.

```text
«WPF View»
ScheduleView

+ DataContext: ScheduleViewModel
```

```text
«WPF View»
ScheduleEditorView

+ DataContext: ScheduleEditorViewModel
```

```text
«WPF View»
LoadingView

+ DataContext: LoadingViewModel
```

```text
«WPF View»
StatisticsView

+ DataContext: StatisticsViewModel
```

```text
ScheduleViewModel

+ Schedule: Schedule?
+ OpenEditorCommand: ICommand
+ InstallCommand: ICommand

+ RefreshAsync(): Task
- UpdateActualStatusAsync(entryId, status): Task
```

```text
ScheduleEditorViewModel

+ Draft: Schedule
+ SaveCommand: ICommand
+ ApplyTemplateCommand: ICommand

- SaveAsync(): Task
- ApplyTemplateAsync(): Task
```

```text
LoadingViewModel

+ Progress: LoadingProgress?
+ IsBusy: bool
+ CompleteCommand: ICommand
+ CancelCommand: ICommand

+ RefreshAsync(): Task
- SelectEntryAsync(entryId): Task
- ConfirmLoadedAsync(entryId): Task
```

```text
StatisticsViewModel

+ Filter: StatisticsFilter
+ Result: StatisticsResult?

+ RefreshAsync(): Task
+ ShowDetailsAsync(entryId): Task
```

• ScheduleViewModel отображает актуальное расписание и статусы; ScheduleEditorViewModel редактирует черновик и вызывает прикладную валидацию.
• LoadingViewModel реагирует на EventsReceived, обновляет состояние через LoadingManager и запрашивает подтверждение неполной загрузки.
• Dispatcher, ICommand, диалоги и навигация используются только в WPF. Модуль UI заменяем; Core и Infrastructure не зависят от WPF.
