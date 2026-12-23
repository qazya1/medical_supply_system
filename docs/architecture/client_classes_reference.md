# Классы клиента

Текстовое представление актуальных SVG. Серые блоки на листах отсылают к определениям на соседних листах.

## 01 · Архитектура клиента

[01_client_classes.svg](client/01_client_classes.svg)

```text
01 · Архитектура клиента
Модульный пользовательский интерфейс: Core не зависит от технологии представления или инфраструктуры.
«package · UI module»
Client.Wpf
Views · ViewModels · App
Заменяемый модуль представления
«package»
Client.Infrastructure
HTTP · EF Core · SQLite
Реализации портов хранения
«package»
Client.Core
Domain · Application · Ports
Прикладные менеджеры и контракты
«external»
Flask device
12 commands · 7 event types
• WPF — самостоятельный модуль UI. Его можно заменить без изменения прикладных менеджеров Core.
• App (composition root) создаёт реализации портов, менеджеры и ViewModel.
• Core объявляет интерфейсы; Infrastructure реализует транспорт и локальное хранение.
• Flask — отдельный процесс устройства; polling инициирует клиент.
Ассоциация — сплошная  |  Зависимость — пунктир  |  Реализация / наследование — треугольник  |  Композиция — чёрный ромб
```

## 02 · Авторизация и сессия

[02_client_classes.svg](client/02_client_classes.svg)

```text
02 · Авторизация и сессия
UC-01 · непрозрачный токен, временный токен только в RAM, защищённое хранение сессии.
AuthenticationManager
- _api: IApiDeviceClient
- _deviceStorage: IDeviceStorage
- _session: SessionContext
- _sessionWrites: SemaphoreSlim
- _temporaryToken: string?
- _temporaryLogin: string?
+ LoginAsync(login, password, ct): Task<AuthResult>
+ ChangePasswordAsync(password, ct): Task<AuthResult>
+ RestoreSessionAsync(): Task<AuthResult>
+ InvalidateSessionAsync(): Task
+ InvalidateSessionAsync(Session rejectedSession):
Task
+ CancelPasswordChange()
+ LogoutAsync(): Task
SessionContext
- _current: Session?
+ Current: Session? { get; }
+ Set(session: Session)
+ Clear()
+ SessionChanged: EventHandler?
«record»
Session
+ Login: string
+ Token: string
+ ExpiresAt: DateTimeOffset
«record»
AuthResult
+ Code: CommandAnswerCode
+ CellCount: int?
+ PasswordChangeRequired: bool
«ссылка · 03»
IApiDeviceClient
«ссылка · 08»
IDeviceStorage
0..1
• Обычная сессия и CellCount сохраняются одним SaveSessionAsync(session, cellCount). SessionContext.Set следует за записью.
• Временные токен и логин живут в RAM. ChangePasswordAsync получает один ответ, WPF показывает инструкцию о кнопке.
• Серверный отказ очищает только отвергнутый экземпляр сессии. Явный выход использует перегрузку без аргумента.
Ассоциация — сплошная  |  Зависимость — пунктир  |  Реализация / наследование — треугольник  |  Композиция — чёрный ромб
```

## 03 · Протокол взаимодействия

[03_client_classes.svg](client/03_client_classes.svg)

```text
03 · Протокол взаимодействия
12 команд устройства. Core использует типизированный API, а JSON остаётся в Infrastructure.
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
HttpApiDeviceClient
- _httpClient: HttpClient
- _session: SessionContext
- static _nextMessageId: long
+ «реализует операции IApiDeviceClient»
+ Dispose()
- SendAsync(command, data, cancellationToken): Task<
ClientAnswer>
- ReadEnvelopeAsync(stream, messageId, cancellationToken):
Task<ClientAnswer>
«record»
DeviceReply<T>
+ Code: CommandAnswerCode
+ Data: T?
«record»
AuthData
+ Token: string?
+ ExpiresAt: DateTimeOffset?
+ CellCount: int?
«wire DTO»
ClientMessage
+ MessageId: long
+ ClientSessionToken: string?
+ Command: CommandType
+ Data: JsonElement?
«wire DTO»
ClientAnswer
+ MessageId: long
+ Result: CommandAnswerCode
+ Data: JsonElement?
«enumeration»
CommandType
Login
ChangePassword
GetDeviceState
SetSchedule
FinishSchedule
StartLoading
SetDeviceTime
SelectLoadingCell
CompleteLoading
CancelLoading
GetEvents
AcknowledgeEvents
«enumeration»
CommandAnswerCode
Success
PasswordChangeRequired
InvalidCredentials
InvalidToken
ConfirmationTimeout
InvalidMode
InvalidData
CellOpen
Busy
Error
«ссылка · 02»
SessionContext
«ссылка · 01»
Flask device
«interface · .NET»
IDisposable
«.NET»
HttpClient
«record»
DeviceReply
+ Code: CommandAnswerCode
• Все операции порта принимают CancellationToken. DeviceReply содержит код, DeviceReply<T> также содержит типизированные данные.
• JSON использует UPPER_SNAKE_CASE. LOGIN и CHANGE_PASSWORD отправляются без обычного токена. Временный токен передаётся в data.
• Адаптер читает обычный токен из SessionContext, сопоставляет MessageId и освобождает HttpClient через Dispose().
Ассоциация — сплошная  |  Зависимость — пунктир  |  Реализация / наследование — треугольник  |  Композиция — чёрный ромб
```

## 04 · Расписания и предметная модель

[04_client_classes.svg](client/04_client_classes.svg)

```text
04 · Расписания и предметная модель
UC-02 · локальное редактирование, шаблоны, дозы и фактические статусы.
ScheduleManager
- _scheduleStorage: IScheduleStorage
- _templateStorage: ITemplateStorage
- _deviceStorage: IDeviceStorage
+ GetCurrentScheduleAsync(): Task<Schedule?>
+ GetDraftAsync(): Task<Schedule?>
+ GetCellCountAsync(): Task<int?>
+ GetTemplatesAsync(): Task<IReadOnlyList<ScheduleTemplate>>
+ CreateDraft(long? sourceId = null): Task<Schedule>
+ ValidateDraftAsync(draft): Task<ValidationResult>
+ SaveScheduleAndPlanAsync(draft): Task<long>
+ UpdateActualStatusAsync(entryId, status, scheduleId = null): Task
+ ApplyTemplateAsync(templateId, startDate): Task<Schedule>
+ SaveTemplateAsync(name, scheduleId): Task
+ DeleteTemplateAsync(templateId): Task
«entity»
Schedule
+ Id: long
+ Status: ScheduleLifecycle
+ InstallationPending: bool
+ Entries: List<ScheduleEntry>
«entity»
ScheduleEntry
+ Id: long
+ ScheduleId: long
+ AppointmentTime: DateTime
+ CellId: int?
+ Doses: List<MedicationDose>
+ ActualStatus: ActualIntakeStatus
«value object»
MedicationDose
+ Name: string
+ TabletCount: int
«entity»
ScheduleTemplate
+ Id: long
+ Name: string
+ Entries: List<TemplateEntry>
«value object»
TemplateEntry
+ DayOffset: int
+ Time: TimeOnly
+ Doses: List<MedicationDose>
«enumeration»
ActualIntakeStatus
Unknown
Taken
NotTaken
Cancelled
«enumeration»
ScheduleLifecycle
Draft
Active
Finished
Replaced
«ссылка · 08»
IScheduleStorage
«ссылка · 08»
ITemplateStorage
«ссылка · 08»
IDeviceStorage
• Черновик может быть пуст в редакторе. Сохранение требует порций и доз, упорядоченных дат, первой даты не раньше now + 5 мин и вместимости CellCount.
• Хранилище назначает ID новому черновику. Редактирование сохраняет прежний ID. InstallationPending защищает отправленную версию.
• В редакторе коллекции порций и доз допускают 0..*. Сохранённый шаблон содержит порции и копии доз без ячеек и статусов.
• Параметр scheduleId имеет тип long?. Если ID передан, ручной статус можно записать лишь после хотя бы одного подтверждения загрузки.
Ассоциация — сплошная  |  Зависимость — пунктир  |  Реализация / наследование — треугольник  |  Композиция — чёрный ромб
```

## 05 · Установка и загрузка

[05_client_classes.svg](client/05_client_classes.svg)

```text
05 · Установка и загрузка
UC-03 · команды устройства, восстановление после потери ответа и наблюдаемое состояние.
LoadingManager
- _api: IApiDeviceClient
- _scheduleStorage: IScheduleStorage
- _deviceState: DeviceStateManager
- _auth: AuthenticationManager
- _session: SessionContext
+ Snapshot: DeviceStateInfo?
+ IsStale: bool
+ RefreshDeviceAsync(ct): Task<OperationResult>
+ PrepareLoadingAsync(scheduleId, ct): Task<OperationResult>
+ RetryInstallationAsync(long scheduleId, DeviceStateInfo observed,
CancellationToken ct): Task<OperationResult>
+ BeginLoadingAsync(scheduleId, ct): Task<OperationResult>
+ SynchronizeTimeAsync(currentTime, ct): Task<OperationResult>
+ SelectEntryAsync(entryId, ct): Task<OperationResult>
+ ConfirmLoadedAsync(entryId, ct): Task
+ GetLoadingProgressAsync(scheduleId, ct): Task<LoadingProgress>
+ CompleteLoadingAsync(scheduleId, allowIncomplete, ct): Task<OperationResult>
+ CancelLoadingAsync(scheduleId, ct): Task<OperationResult>
+ FinishScheduleAsync(scheduleId, ct): Task<OperationResult>
DeviceStateManager
- _api: IApiDeviceClient
- _snapshot: DeviceStateInfo?
- _isStale: bool
- _generation: long
- _refresh: SemaphoreSlim
+ Snapshot: DeviceStateInfo?
+ IsStale: bool
+ StateChanged: EventHandler?
+ RefreshAsync(cancellationToken): Task<DeviceReply<
DeviceStateInfo>>
+ MarkStale()
«record»
DeviceStateInfo
+ Mode: DeviceState
+ ScheduleId: long?
+ CellsStates: IReadOnlyList<CellState>
+ SelectedCellId: int?
+ LoadingOpenedCells: IReadOnlyList<int>?
+ TimeSynchronized: bool
«enumeration»
DeviceState
Idle
Execution
Loading
AwaitingLoading
«enumeration»
CellState
Locked
Unlocked
Opened
«record»
DeviceScheduleEntry
+ CellId: int
+ AppointmentTime: DateTime
«record»
LoadingProgress
+ ScheduleId: long
+ SelectedCellId: int?
+ OpenedCellIds: IReadOnlyList<int>
+ ConfirmedEntryIds: IReadOnlyList<long>
+ TimeSynchronized: bool
«record»
OperationResult
+ Code: CommandAnswerCode?
+ IsSuccess: bool
+ IsStateUncertain: bool
+ Error: string?
«ссылка · 03»
IApiDeviceClient
«ссылка · 08»
IScheduleStorage
«ссылка · 04»
Schedule
«ссылка · 02»
AuthenticationManager
«ссылка · 02»
SessionContext
• LoadingManager сверяет снимок и сессию. Первая отправка защищает черновик; повтор той же версии требует подтверждения и сверки mode/ID.
• RefreshAsync сериализован. MarkStale увеличивает поколение, поэтому поздний ответ может сохранить IsStale.
• Клиент активирует только подтверждённый план. При замене или закрытии ClosedAt может остаться NULL. AllowIncomplete относится к клиенту.
Ассоциация — сплошная  |  Зависимость — пунктир  |  Реализация / наследование — треугольник  |  Композиция — чёрный ромб
```

## 06 · Получение событий

[06_client_classes.svg](client/06_client_classes.svg)

```text
06 · Получение событий
SYS-02 · polling выполняется в клиенте, после локального commit отправляется ACK.
EventsReceiver
- _api: IApiDeviceClient
- _eventStorage: IEventStorage
- _auth: AuthenticationManager
- _deviceState: DeviceStateManager
- _session: SessionContext
- _intervalTicks: long
- _running: int
+ EventsReceived: EventHandler<IReadOnlyList<
DeviceEvent>>?
+ SynchronizationStatusChanged: EventHandler<bool>?
+ RunAsync(ct: CancellationToken): Task
+ SetInterval(value: TimeSpan)
- PollOnceAsync(session: Session, ct:
CancellationToken): Task<CommandAnswerCode>
«record»
DeviceEvent
+ EventId: long
+ EventType: DeviceEventType
+ OccurredAt: DateTime
+ ScheduleId: long?
+ DeviceMode: DeviceState
+ CellId: int?
+ ErrorCode: string?
«enumeration»
DeviceEventType
CellUnlocked
CellOpened
CellClosed
CellLocked
IntakeDue
LoadingRequired
DeviceError
«ссылка · 03»
IApiDeviceClient
«ссылка · 08»
IEventStorage
«ссылка · 02»
AuthenticationManager
«ссылка · 05»
DeviceStateManager
«ссылка · 05»
DeviceState
«ссылка · 02»
SessionContext
• App владеет задачей и отменой. RunAsync следит за одним циклом и захваченным экземпляром Session.
• Непустой пакет: commit → MarkStale даже при дубликатах → EventsReceived только для новых записей → ACK ID пакета.
• При INVALID_TOKEN аннулируется отвергнутая сессия. При сбое цикл применяет задержку 5 с, штатный интервал WPF составляет 2 с.
• Из wire data извлекаются CellId и ErrorCode. Текущий режим приходит из снимка устройства.
Ассоциация — сплошная  |  Зависимость — пунктир  |  Реализация / наследование — треугольник  |  Композиция — чёрный ромб
```

## 07 · История и статистика

[07_client_classes.svg](client/07_client_classes.svg)

```text
07 · История и статистика
UC-05 · исключительно локальные данные; факты доступа отделены от подтверждённого приёма.
StatisticsManager
- scheduleStorage: IScheduleStorage
- eventStorage: IEventStorage
+ GetStatisticsAsync(filter): Task<StatisticsResult>
+ GetIntakeDetailsAsync(entryId): Task<IntakeDetails>
«record»
StatisticsFilter
+ From: DateTime?
+ To: DateTime?
+ ScheduleId: long?
+ MedicationName: string?
«record»
StatisticsResult
+ Summary: IntakeTotals
+ Daily: IReadOnlyList<DailyStats>
+ ByMedication: IReadOnlyList<MedicationStats>
+ History: IReadOnlyList<IntakeDetails>
«record»
IntakeDetails
+ Entry: ScheduleEntry
+ ScheduleId: long
+ FirstOpenedAt: DateTime?
+ Deviation: TimeSpan?
+ AccessEvidence: AccessEvidence
+ Events: IReadOnlyList<DeviceEvent>
+ OpeningCount: int
+ RepeatedOpeningCount: int { get; }
+ IsUpcoming: bool
«enumeration»
AccessEvidence
AccessRegistered
NoOpeningRegistered
Unknown
«ссылка · 04»
ScheduleEntry
«ссылка · 06»
DeviceEvent
«ссылка · 08»
IScheduleStorage
«ссылка · 08»
IEventStorage
• Расчёт на основе scheduleId + cellId и событий Execution. Первое открытие — свидетельство доступа, не приёма лекарства.
• Учитываются подтверждённые оператором статусы; будущие и отменённые пункты исключаются из показателей исполнения.
Отсутствие открытия не доказывает пропуск.
• IntakeDetails входит в History. Выбор строки использует готовые детали, отдельное обновление читает события этой порции.
Ассоциация — сплошная  |  Зависимость — пунктир  |  Реализация / наследование — треугольник  |  Композиция — чёрный ромб
IntakeTotals
+ Planned: int
+ Taken: int
+ NotTaken: int
+ UnknownWithAccess: int
+ UnknownWithoutConfirmedAccess: int
DailyStats
+ Date: DateOnly
+ Planned: int
+ Taken: int
+ NotTaken: int
MedicationStats
+ MedicationName: string
+ Planned: long
+ Taken: long
+ NotTaken: long
+ Unknown: long
```

## 08 · Локальное хранение

[08_client_classes.svg](client/08_client_classes.svg)

```text
08 · Локальное хранение
Четыре специализированных порта Core, четыре реализации Infrastructure и одна общая SQLite БД.
«interface · Core»
IDeviceStorage
+ SaveSessionAsync(Session session, int?
cellCount = null): Task
+ GetSessionAsync(): Task<Session?>
+ ClearSessionAsync(): Task
+ GetCellCountAsync(): Task<int?>
+ SaveCellCountAsync(int count): Task
«Infrastructure»
DeviceStorage
- database: LocalDatabase
+ «implements IDeviceStorage»
- ProtectToken(token): byte[]
- UnprotectToken(data): string
«interface · Core»
IScheduleStorage
+ GetCurrentScheduleAsync(): Task<Schedule?>
+ GetDraftAsync(): Task<Schedule?>
+ GetScheduleAsync(id): Task<Schedule?>
+ SaveDraftAsync(draft): Task<long>
+ SetInstallationPendingAsync(long id, bool pending): Task
+ ActivateScheduleAsync(long id, DateTime? replacedAt): Task
+ FinishScheduleAsync(long id, DateTime? closedAt): Task
+ UpdateActualStatusAsync(entryId, status): Task
+ ConfirmLoadedAsync(entryId): Task
+ GetLoadingConfirmationsAsync(id): Task<IReadOnlyList<long>>
+ ReadHistoryAsync(filter): Task<IReadOnlyList<ScheduleEntry>>
+ GetIntakeEntryAsync(entryId): Task<ScheduleEntry?>
«Infrastructure»
ScheduleStorage
- database: LocalDatabase
+ «implements IScheduleStorage»
«interface · Core»
ITemplateStorage
+ GetTemplateAsync(id): Task<ScheduleTemplate?>
+ GetTemplatesAsync():
  Task<IReadOnlyList<ScheduleTemplate>>
+ SaveTemplateAsync(template): Task
+ DeleteTemplateAsync(id): Task
«Infrastructure»
TemplateStorage
- database: LocalDatabase
+ «implements ITemplateStorage»
«interface · Core»
IEventStorage
+ SaveEventsAsync(events):
  Task<IReadOnlyList<DeviceEvent>>
+ ReadEventsAsync(scheduleId, cellId):
  Task<IReadOnlyList<DeviceEvent>>
«Infrastructure»
EventStorage
- database: LocalDatabase
+ «implements IEventStorage»
«ссылка · 02»
Session
«ссылка · 04»
Schedule
«ссылка · 04»
ScheduleEntry
«ссылка · 07»
StatisticsFilter
«ссылка · 04»
ScheduleTemplate
«ссылка · 06»
DeviceEvent
«Infrastructure»
LocalDatabase
- _databasePath: string
- _options: DbContextOptions<ClientDbContext>
+ InitializeAsync(): Task
+ CreateContext(): ClientDbContext
• Один LocalDatabase на приложение. Каждый вызов хранилища получает короткоживущий ClientDbContext. InitializeAsync вызывает MigrateAsync.
• DeviceStorage сохраняет защищённый токен и CellCount одним SaveChangesAsync. EventStorage дедуплицирует по PK DeviceEvents.EventId.
• Активация нового плана и закрытие предыдущего входят в одну транзакцию. Параметр ClosedAt допускает null.
Ассоциация — сплошная  |  Зависимость — пунктир  |  Реализация / наследование — треугольник  |  Композиция — чёрный ромб
«Infrastructure»
ClientDbContext
+ ClientDbContext(options)
# OnModelCreating(builder)
«EF Core»
DbContext
```

## 09 · WPF: запуск, навигация и вход

[09_client_classes.svg](client/09_client_classes.svg)

```text
09 · WPF: запуск, навигация и вход
MVVM · App собирает зависимости, MainViewModel управляет навигацией, View отображает данные.
«WPF · composition root»
App
- _pollingCancellation: CancellationTokenSource?
- _pollingTask: Task?
- _polledSession: Session?
- _session: SessionContext?
# OnStartup(e)
# OnExit(e)
- OnSessionChanged(sender, e)
- ReconcilePollingAsync(): Task
- StopPollingAsync(): Task
- OnMainWindowClosing(sender, e)
«WPF View»
MainWindow
+ DataContext: MainViewModel
MainViewModel
+ CurrentViewModel: ViewModelBase?
- _auth: AuthenticationManager
- _schedule: ScheduleManager
- _loading: LoadingManager
- _statistics: StatisticsManager
- _eventStorage: IEventStorage
+ ShowLogin()
+ ShowChangePassword()
+ ShowSchedule()
+ ShowScheduleEditor(draft,
hasSavedDraft)
+ ShowLoading(schedule, message =
null)
+ ShowStatistics()
+ NavigateTo(viewModel)
«abstract»
ViewModelBase
+ PropertyChanged:
PropertyChangedEventHandler?
# OnPropertyChanged(name =
null)
«WPF View»
LoginView
+ DataContext: LoginViewModel
«WPF View»
ChangePasswordView
+ DataContext: ChangePasswordViewModel
LoginViewModel
+ Login: string
+ Error: string?
+ IsBusy: bool
+ LoginCommand: ICommand
- LoginAsync(password): Task
ChangePasswordViewModel
+ IsBusy: bool
+ Error: string?
+ Instruction: string
+ CanSubmit: bool
+ ChangePasswordCommand: ICommand
+ BackToLogin()
- ChangePasswordAsync(password): Task
«ссылка · 02»
AuthenticationManager
«ссылка · 06»
EventsReceiver
«WPF»
Application
«interface · .NET»
INotifyPropertyChanged
• App собирает LocalDatabase, хранилища, транспорт, Core и MainViewModel. MainWindow использует WPF DataTemplates для CurrentViewModel.
• SessionChanged ставит сверку в Dispatcher. App отменяет и дожидается polling до запуска новой задачи или освобождения HTTP.
• LoginViewModel и ChangePasswordViewModel принимают пароль через AsyncPasswordCommand. Core не зависит от WPF.
Ассоциация — сплошная  |  Зависимость — пунктир  |  Реализация / наследование — треугольник  |  Композиция — чёрный ромб
```

## 10 · WPF: рабочие экраны

[10_client_classes.svg](client/10_client_classes.svg)

```text
10 · WPF: рабочие экраны
MVVM · тонкие ViewModel используют менеджеры Core; Views связываются через DataContext.
«WPF View»
ScheduleView
+ DataContext: ScheduleViewModel
«WPF View»
ScheduleEditorView
+ DataContext: ScheduleEditorViewModel
«WPF View»
LoadingView
+ DataContext: LoadingViewModel
«WPF View»
StatisticsView
+ DataContext: StatisticsViewModel
ScheduleViewModel
+ Schedule: Schedule?
+ Draft: Schedule?
+ OpenEditorCommand: ICommand
+ InstallCommand: ICommand
+ StartLoadingCommand: ICommand
+ UpdateResultCommand: ICommand
+ RefreshAsync(): Task
- InstallAsync(): Task
ScheduleEditorViewModel
+ Items: ObservableCollection<
EditableScheduleEntry>
+ Templates: IReadOnlyList<
ScheduleTemplate>
+ SaveCommand: ICommand
+ ApplyTemplateCommand: ICommand
+ InitializeAsync(): Task
- SaveAsync(): Task
- ApplyTemplateAsync(): Task
LoadingViewModel
+ Progress: LoadingProgress?
+ Rows: IReadOnlyList<LoadingRow>
+ SelectedEntryId: long?
+ SelectCommand: ICommand
+ ConfirmCommand: ICommand
+ CompleteCommand: ICommand
+ CancelCommand: ICommand
+ SynchronizeCommand: ICommand
+ RefreshAsync(): Task
+ RequestRefresh()
StatisticsViewModel
+ Result: StatisticsResult?
+ History: IReadOnlyList<HistoryRow>
+ SelectedRow: HistoryRow?
+ Details: HistoryRow?
+ RefreshDetailsCommand: ICommand
+ UpdateStatusCommand: ICommand
+ RefreshAsync(): Task
+ ShowDetailsAsync(entryId): Task
«ссылка · 09»
ViewModelBase
«ссылка · 04»
ScheduleManager
«ссылка · 05»
LoadingManager
«ссылка · 07»
StatisticsManager
«ссылка · 09»
MainViewModel
«ссылка · 08»
IEventStorage
• ScheduleViewModel использует ScheduleManager, LoadingManager и IEventStorage. ScheduleEditorViewModel сохраняет черновик через ScheduleManager.
• EventsReceiver → App → MainViewModel → LoadingViewModel.RequestRefresh(). Управляющие команды загрузки вызывает LoadingManager.
• StatisticsViewModel читает через StatisticsManager и сохраняет ручное уточнение через ScheduleManager. Views используют DataContext.
• ScheduleViewModel передаёт Schedule.Id при сохранении статуса. StatisticsViewModel вызывает ту же операцию без ID расписания.
Ассоциация — сплошная  |  Зависимость — пунктир  |  Реализация / наследование — треугольник  |  Композиция — чёрный ромб
```
