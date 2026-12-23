# Диаграммы последовательностей

Текстовое представление актуальных SVG. Стрелка → обозначает вызов или создание, ⇢ — результат. Ссылки ref раскрываются на соответствующем листе.

## Инициализация устройства

[00_device_init.svg](00_device_init.svg)

Сборка Flask · восстановление из SQLite · запуск таймера после проверки состояния

```text
Сборка приложения
main.py → main.py · create_app(..., start_timer=True)
main.py → MemoryDriver · «create» MemoryDriver(database_path)
main.py → PhysicalDevice · «create» PhysicalDevice(cell_count)
main.py → UsersManager · «create» UsersManager(memory_driver)
main.py → ScheduleManager · «create» ScheduleManager(memory_driver, cell_count)
main.py → DeviceController · «create» DeviceController(physical, memory, users, schedule, journal, state_lock)
DeviceController → DeviceController · «create» CellsController(physical)
DeviceController → DeviceTimer · «create» DeviceTimer(on_timer_tick)
Сборка также создаёт EventJournal, CommandMessageProcessor, HTTPClientConnector, PhysicalEventsDetector и PhysicalDeviceInterface. Контроллеры и физические действия используют общий RLock.
main.py → Flask · «create» Flask(__name__) и app.extensions
Инициализация
main.py → DeviceController · initialize(factory_login, factory_password, start_timer)
critical [Общая state_lock]
  DeviceController → MemoryDriver · initialize() → создать схему SQLite
  DeviceController → MemoryDriver · transaction()
  DeviceController → UsersManager · ensure_factory_credentials(login, password)
  opt [Пустая база]
    UsersManager → MemoryDriver · write_credentials(заводская запись)
  end
  DeviceController → ScheduleManager · restore_schedule()
  ScheduleManager → MemoryDriver · read_schedule()
  MemoryDriver ⇢ ScheduleManager · Schedule | None
  DeviceController → MemoryDriver · read_runtime_state()
  MemoryDriver ⇢ DeviceController · DeviceRuntimeState | None
  alt [Пустая база, расписание отсутствует]
    DeviceController → MemoryDriver · write_runtime_state(snapshot: IDLE)
  [Сохранённое состояние]
    DeviceController → DeviceController · _validate_snapshot(snapshot, schedule)
    DeviceController → PhysicalDevice · restore_cell_states(snapshot.physical_cell_states)
    DeviceController → DeviceController · restore_access(...) → reconcile_physical_states()
    opt [EXECUTION]
      DeviceController → DeviceController · restore_execution_selection()
    end
    opt [LOADING или AWAITING_LOADING]
      DeviceController → DeviceController · «create» CellsLoadingController(cell_count)
      DeviceController → DeviceController · restore_opened_cells(snapshot.loading_opened_cells)
    end
    DeviceController → DeviceTimer · restore_clock(snapshot.clock_offset)
    DeviceController → DeviceController · Восстановить режим, очередь, opened_cells, выбор LOADING и отметки уведомлений
  end
  DeviceController → MemoryDriver · Выход из transaction() → commit
  break [Инициализация SQLite, учётная запись или структура снимка невалидны]
    DeviceController → DeviceController · shutdown(): остановить таймер и закрыть память
    DeviceController ⇢ main.py · Исключение запуска
  end
  opt [EXECUTION]
    DeviceController → DeviceController · _execution_ready(): проверить наступившие порции, очередь и физический доступ
    Несогласованное время или очередь блокируют новый доступ. При согласованном состоянии ближайший тик добавляет наступившее за простой.
  end
  DeviceController → DeviceController · register_command_executor_factories()
  opt [start_timer]
    DeviceController → DeviceTimer · start()
  end
end
DeviceController ⇢ main.py · Инициализация завершилась
main.py → Flask · register_client_endpoints(); register_physical_endpoints()
main.py → Flask · run(threaded=True, use_reloader=False)
Flask ⇢ main.py · Завершение сервера
main.py → DeviceController · finally: shutdown()
DeviceController → DeviceTimer · stop() и join вне общей state_lock
DeviceController → MemoryDriver · close()
```

## Инициализация клиентского приложения

[00_client_init.svg](00_client_init.svg)

Состав приложения · миграции SQLite · восстановление сессии и управление polling

```text
Запуск WPF
App → App · OnStartup(e)
App → LocalDatabase / EF Core · «create» LocalDatabase(databasePath)
App → LocalDatabase / EF Core · InitializeAsync() → Database.MigrateAsync()
alt [Ошибка инициализации / чтения SQLite]
  App → App · Сообщение об ошибке и Shutdown(1)
[База доступна]
  App → DeviceStorage · «create» DeviceStorage(database)
  App → SessionContext · «create» SessionContext()
  App → AuthenticationManager · «create» AuthenticationManager(api, storage, session)
  App → EventsReceiver · «create» EventsReceiver(api, storage, auth, state, session, 2 с)
  App также собирает HttpClient, HTTP-адаптер, хранилища расписаний, шаблонов и событий и прикладные менеджеры.
  App → MainViewModel · «create» MainViewModel(auth, schedule, loading, statistics, eventStorage, cancellationToken)
  App → AuthenticationManager · RestoreSessionAsync()
  AuthenticationManager → DeviceStorage · GetSessionAsync()
  alt [Строки нет или токен не расшифрован]
    DeviceStorage ⇢ AuthenticationManager · null
    AuthenticationManager → SessionContext · Clear()
    AuthenticationManager ⇢ App · InvalidToken
    App → MainViewModel · ShowLogin()
  [Прочитана просроченная сессия]
    DeviceStorage ⇢ AuthenticationManager · Session
    AuthenticationManager → SessionContext · Clear()
    AuthenticationManager → DeviceStorage · ClearSessionAsync()
    AuthenticationManager ⇢ App · InvalidToken
    App → MainViewModel · ShowLogin()
  [Прочитана неистёкшая сессия]
    DeviceStorage ⇢ AuthenticationManager · Session
    AuthenticationManager → DeviceStorage · GetCellCountAsync()
    AuthenticationManager → SessionContext · Set(savedSession)
    AuthenticationManager ⇢ App · Success
    App → MainViewModel · ShowSchedule()
  end
  App → MainWindow · «create» MainWindow { DataContext = viewModel }
  App → MainWindow · Show()
  App → SessionContext · Подписаться на SessionChanged
  App → EventsReceiver · Подписаться на события опроса
  App → App · ReconcilePollingAsync()
end
Смена сессии и закрытие
opt [Startup или SessionChanged через Dispatcher]
  App → App · Сверить текущий экземпляр с _polledSession
  alt [Сессия изменилась]
    App → EventsReceiver · StopPollingAsync(): отменить токен и дождаться старой задачи
    EventsReceiver ⇢ App · Опрос завершён
    opt [Есть действующая локальная сессия]
      App → EventsReceiver · RunAsync(linkedCt)
      ref  SYS02B · один цикл для экземпляра сессии. Локальные данные доступны при сбое связи.
    end
    opt [Сессия очищена]
      App → MainViewModel · ShowLogin()
    end
  [Тот же экземпляр]
    App → App · Оставить текущий цикл
  end
end
alt [Закрытие окна]
  MainWindow → App · Closing
  App → App · Отменить первое закрытие и _shutdown
  App → EventsReceiver · ReconcilePollingAsync() → StopPollingAsync()
  EventsReceiver ⇢ App · Задача завершилась
  App → MainWindow · Повторно закрыть окно
  App → App · OnExit() → освобождение HTTP и токенов отмены
[Явный локальный выход или INVALID_TOKEN]
  alt [Оператор выходит с рабочего экрана]
    MainViewModel → AuthenticationManager · LogoutAsync()
    AuthenticationManager → DeviceStorage · ClearSessionAsync()
    AuthenticationManager → SessionContext · Clear() → SessionChanged
  [Опрос получил INVALID_TOKEN]
    ref  SYS02B · аннулировать только отвергнутый экземпляр сессии.
  end
end
При Shutdown в обход Closing завершение отменённого опроса предшествует освобождению HTTP. Закрытие окна сохраняет сессию для следующего запуска.
```

## Общий механизм выполнения команд

[CMD.svg](CMD.svg)

Один HTTP POST · авторизация и режим · фабрика конкретного исполнителя

```text
HttpApiDeviceClient → HTTPClientConnector · POST /api/command (ClientMessage)
HTTPClientConnector → HTTPClientConnector · parse_message(request)
alt [Некорректный envelope или тип содержимого]
  HTTPClientConnector ⇢ HttpApiDeviceClient · HTTP 400 / 415
[Неизвестная команда или недопустимый payload]
  HTTPClientConnector ⇢ HttpApiDeviceClient · ClientAnswer(INVALID_DATA)
[Сообщение разобрано]
  HTTPClientConnector → CommandMessageProcessor · process_message(message)
  opt [Защищённая команда]
    CommandMessageProcessor → DeviceController · Войти в общую state_lock до конца проверки и выполнения
    CommandMessageProcessor → CommandMessageProcessor · check_authorization(message.client_session_token)
    CommandMessageProcessor → UsersManager · validate_session(token)
    UsersManager ⇢ CommandMessageProcessor · bool
    break [Токен отклонён]
      CommandMessageProcessor ⇢ HTTPClientConnector · ClientAnswer(INVALID_TOKEN)
      HTTPClientConnector ⇢ HttpApiDeviceClient · HTTP 200 и JSON INVALID_TOKEN
    end
  end
  CommandMessageProcessor → DeviceController · command_execution(message)
  DeviceController → DeviceController · Захватить state_lock, проверить current_command
  alt [Есть текущий исполнитель]
    DeviceController ⇢ CommandMessageProcessor · BUSY
  [Фабрика (command, state) отсутствует]
    DeviceController ⇢ CommandMessageProcessor · INVALID_MODE
  [Фабрика найдена]
    DeviceController → DeviceCommandExecutor · «create» factory() → current_command
    alt [Обычная команда]
      DeviceController → DeviceCommandExecutor · execute(message) под RLock
      DeviceCommandExecutor ⇢ DeviceController · ClientAnswer
    [CHANGE_PASSWORD]
      DeviceController → DeviceController · Освободить внешнюю блокировку контроллера
      DeviceController → DeviceCommandExecutor · execute(message)
      ref  UC01B · короткие секции под RLock, ожидание Event вне общей блокировки.
      DeviceCommandExecutor ⇢ DeviceController · ClientAnswer
      DeviceController → DeviceController · Снова захватить state_lock
    end
    DeviceController → DeviceController · finally: release_command()
    DeviceController ⇢ CommandMessageProcessor · ClientAnswer
  end
  opt [Защищённая команда]
    CommandMessageProcessor → DeviceController · Выйти из внешней state_lock
  end
  CommandMessageProcessor ⇢ HTTPClientConnector · ClientAnswer
  HTTPClientConnector → HTTPClientConnector · make_response(answer)
  HTTPClientConnector ⇢ HttpApiDeviceClient · HTTP 200 и JSON ответа
  HttpApiDeviceClient → HttpApiDeviceClient · Сверить MessageId и разобрать код/данные
end
Неожиданное исключение обработки даёт HTTP 500. Сетевой тайм-аут не содержит кода устройства. Изменяющие команды сверяются с состоянием.
```

## UC-01 · Вход оператора

[UC01A.svg](UC01A.svg)

Обычная сессия или первичный вход · локальный commit перед публикацией сессии

```text
Оператор → LoginViewModel · Ввести логин и пароль
LoginViewModel → AuthenticationManager · LoginAsync(login, password, ct)
AuthenticationManager → AuthenticationManager · CancelPasswordChange()
AuthenticationManager → HttpApiDeviceClient · LoginAsync(login, password, ct)
ref  CMD · LOGIN, фабрика LoginCommandExecutor, обычный токен не передаётся.
LoginCommandExecutor → UsersManager · login(login, password)
UsersManager → MemoryDriver / DeviceStorage · read_credentials()
MemoryDriver / DeviceStorage ⇢ UsersManager · Учётная запись | None
alt [Неверные учётные данные]
  UsersManager ⇢ LoginCommandExecutor · INVALID_CREDENTIALS
  HttpApiDeviceClient ⇢ AuthenticationManager · DeviceReply(InvalidCredentials)
  AuthenticationManager ⇢ LoginViewModel · AuthResult с ошибкой
[Ошибка доступа к SQLite]
  UsersManager ⇢ LoginCommandExecutor · ERROR
  HttpApiDeviceClient ⇢ AuthenticationManager · DeviceReply(Error)
  AuthenticationManager ⇢ LoginViewModel · AuthResult с ошибкой
[Заводская учётная запись]
  UsersManager → UsersManager · _create_temporary_token() → срок 5 минут monotonic
  UsersManager ⇢ LoginCommandExecutor · PASSWORD_CHANGE_REQUIRED, temporary_token
  HttpApiDeviceClient ⇢ AuthenticationManager · AuthData(token, expiresAt=null, cellCount=null)
  AuthenticationManager → AuthenticationManager · Сохранить временные логин и токен в RAM
  AuthenticationManager ⇢ LoginViewModel · AuthResult(PasswordChangeRequired)
  LoginViewModel → SessionContext / App · ShowChangePassword()
  ref  UC01B · смена пароля по аппаратному подтверждению.
[Обычная учётная запись]
  UsersManager → MemoryDriver / DeviceStorage · write_session_token(token_hash, expires_at)
  UsersManager ⇢ LoginCommandExecutor · SUCCESS, токен и срок 30 суток
  HttpApiDeviceClient ⇢ AuthenticationManager · AuthData(token, expiresAt, cellCount)
  AuthenticationManager → MemoryDriver / DeviceStorage · SaveSessionAsync(session, cellCount)
  Один вызов EF SaveChangesAsync записывает параметры и защищённую обычную сессию. При отказе запись и публикация сессии считаются неуспешными.
  MemoryDriver / DeviceStorage ⇢ AuthenticationManager · Локальная запись завершена
  AuthenticationManager → SessionContext / App · Set(session) → SessionChanged
  AuthenticationManager ⇢ LoginViewModel · AuthResult(Success)
  LoginViewModel → SessionContext / App · ShowSchedule()
  ref  00_client_init · App реагирует на SessionChanged и управляет polling.
end
```

## UC-01 · Первичная смена пароля

[UC01B.svg](UC01B.svg)

Смена пароля · кнопка за 30 с · HttpClient ждёт до 45 с

```text
loop [Повтор по решению оператора, пока действует временный токен]
  Оператор → ChangePasswordViewModel · Ввести новый пароль, подтвердить действие
  ChangePasswordViewModel → AuthenticationManager / HTTP API · ChangePasswordAsync(password, ct)
  ref  CMD · CHANGE_PASSWORD(temporaryToken, newPassword), без обычного токена.
  DeviceController → ChangePasswordCommandExecutor · execute(message)
  critical [Подготовка под state_lock]
    ChangePasswordCommandExecutor → UsersManager · validate_temporary_token(token)
    ChangePasswordCommandExecutor → UsersManager · prepare_password_change(password)
    UsersManager ⇢ ChangePasswordCommandExecutor · Подготовленные credentials либо отказ
    alt [Токен просрочен или данные недопустимы]
      ChangePasswordCommandExecutor → ChangePasswordCommandExecutor · Подготовить результат INVALID_TOKEN / INVALID_DATA / ERROR
    [Подготовка успешна]
      ChangePasswordCommandExecutor → ChangePasswordCommandExecutor · Установить deadline и awaiting_confirmation
    end
  end
  opt [Ожидание подготовлено]
    par [HTTP: hardware_accepted.wait(remaining) вне RLock]
      ChangePasswordCommandExecutor → ChangePasswordCommandExecutor · Ожидать Event либо дедлайн
    [Физический интерфейс: нажатие до дедлайна]
      Оператор → PhysicalDeviceInterface / Detector · push_button()
      PhysicalDeviceInterface / Detector → DeviceController · receive_physical_event(BUTTON_PRESSED) под общей RLock
      DeviceController → ChangePasswordCommandExecutor · is_awaiting_confirmation() → ack_hardware_accept()
      ChangePasswordCommandExecutor → ChangePasswordCommandExecutor · Записать confirmed_at и Event.set()
      Принятое подтверждение завершает действие кнопки. Истёкшее ожидание уступает обычному действию режима.
    end
    critical [Завершение снова под state_lock]
      alt [Подтверждение своевременное]
        ChangePasswordCommandExecutor → UsersManager · change_password(token, credentials)
        UsersManager → MemoryDriver · transaction()
        UsersManager → MemoryDriver · read_credentials()
        UsersManager → UsersManager · Повторно проверить токен и заводской флаг
        alt [Проверки пройдены]
          UsersManager → MemoryDriver · write_credentials(..., is_factory=False)
          UsersManager → MemoryDriver · write_session_token(token_hash, expires_at)
          alt [commit успешен]
            MemoryDriver ⇢ UsersManager · Commit
            UsersManager → UsersManager · _revoke_temporary_token()
            UsersManager ⇢ ChangePasswordCommandExecutor · SUCCESS(token, expires_at)
          [Ошибка записи]
            MemoryDriver ⇢ UsersManager · Rollback
            UsersManager ⇢ ChangePasswordCommandExecutor · ERROR
          end
        [Недействительный токен или уже сменённый пароль]
          UsersManager ⇢ ChangePasswordCommandExecutor · INVALID_TOKEN
        end
      [Нет своевременного подтверждения]
        ChangePasswordCommandExecutor → ChangePasswordCommandExecutor · CONFIRMATION_TIMEOUT
      end
    end
  end
  ChangePasswordCommandExecutor → ChangePasswordCommandExecutor · finally под RLock: очистить ожидание, confirmed_at и временные данные исполнителя
  ChangePasswordCommandExecutor ⇢ DeviceController · ClientAnswer
  DeviceController → DeviceController · finally: release_command() под RLock
  DeviceController ⇢ AuthenticationManager / HTTP API · Один окончательный HTTP-ответ
  alt [SUCCESS]
    AuthenticationManager / HTTP API → AuthenticationManager / HTTP API · CancelPasswordChange()
    AuthenticationManager / HTTP API → DeviceStorage / SessionContext · SaveSessionAsync(session, cellCount): единая локальная запись
    DeviceStorage / SessionContext ⇢ AuthenticationManager / HTTP API · Commit
    AuthenticationManager / HTTP API → DeviceStorage / SessionContext · SessionContext.Set(session) → SessionChanged
    AuthenticationManager / HTTP API ⇢ ChangePasswordViewModel · Success
    ChangePasswordViewModel → ChangePasswordViewModel · Показать расписание
    ref  00_client_init · App согласует новый polling.
  [INVALID_TOKEN]
    AuthenticationManager / HTTP API → AuthenticationManager / HTTP API · CancelPasswordChange()
    AuthenticationManager / HTTP API ⇢ ChangePasswordViewModel · Повторный вход
  [Тайм-аут, отказ или потеря ответа]
    AuthenticationManager / HTTP API ⇢ ChangePasswordViewModel · Ошибка или неопределённый результат
    Повтор возможен до истечения временного токена. При потере ответа после смены пароля можно проверить вход с новым паролем.
  end
end
```

## UC-02 · Управление расписанием

[UC02.svg](UC02.svg)

Локальные черновик, план загрузки и шаблоны · активный цикл хранится отдельно

```text
Оператор → ScheduleViewModel · Открыть расписание
ScheduleViewModel → ScheduleManager · GetCurrentScheduleAsync() и GetDraftAsync()
ScheduleManager → IScheduleStorage · Прочитать активный план и черновик
IScheduleStorage ⇢ ScheduleManager · Schedule? и Draft?
ScheduleManager ⇢ ScheduleViewModel · Активное расписание и черновик
opt [Уточнить результаты активного цикла]
  Оператор → ScheduleViewModel · Выбрать Unknown, Taken или NotTaken
  ScheduleViewModel → ScheduleManager · UpdateActualStatusAsync(entryId, status, Schedule.Id)
  ScheduleManager → IScheduleStorage · GetLoadingConfirmationsAsync(Schedule.Id)
  IScheduleStorage ⇢ ScheduleManager · Подтверждённые порции
  alt [Есть хотя бы одно подтверждение загрузки]
    ScheduleManager → IScheduleStorage · UpdateActualStatusAsync(entryId, status)
    IScheduleStorage ⇢ ScheduleManager · Запись завершена
    ScheduleManager ⇢ ScheduleViewModel · Успех
    ScheduleViewModel ⇢ Оператор · Обновить экран
  [Подтверждений загрузки нет]
    ScheduleManager ⇢ ScheduleViewModel · InvalidOperationException
    ScheduleViewModel ⇢ Оператор · Показать ошибку
  end
end
Оператор → ScheduleViewModel · Продолжить черновик или создать новый
ScheduleViewModel → ScheduleManager · GetDraftAsync()
alt [Черновик защищён InstallationPending]
  ScheduleViewModel ⇢ Оператор · Сначала согласовать установку (UC03A)
[Редактирование доступно]
  alt [Продолжить существующий черновик]
    ScheduleViewModel → ScheduleViewModel · Использовать сохранённый ID
  [Создать новый или копию]
    opt [Уже есть незакреплённый черновик]
      ScheduleViewModel → Оператор · Подтвердить замену при сохранении
      break [Оператор отказался]
        ScheduleViewModel ⇢ Оператор · Вернуться на экран расписания
      end
    end
    ScheduleViewModel → ScheduleManager · CreateDraft(sourceId?)
    opt [Выбрано исходное расписание]
      ScheduleManager → IScheduleStorage · GetScheduleAsync(sourceId)
      IScheduleStorage ⇢ ScheduleManager · Schedule
      ScheduleManager → ScheduleManager · Копировать даты и дозы. ID нового черновика равен 0
    end
    ScheduleManager ⇢ ScheduleViewModel · Черновик
  end
  ScheduleViewModel → ScheduleEditorViewModel · «create» ShowScheduleEditor(draft, hasSavedDraft)
  ScheduleEditorViewModel → ScheduleManager · GetCellCountAsync() и GetTemplatesAsync()
  ScheduleManager → IDeviceStorage · GetCellCountAsync()
  ScheduleManager → ITemplateStorage · GetTemplatesAsync()
  loop [Редактирование до сохранения или возврата]
    Оператор → ScheduleEditorViewModel · Создать, изменить, удалить или очистить порции и дозы
    opt [Оператор применяет шаблон]
      Оператор → ScheduleEditorViewModel · Выбрать шаблон, дату и подтвердить замену содержимого при необходимости
      ScheduleEditorViewModel → ScheduleManager · ApplyTemplateAsync(templateId, startDate)
      ScheduleManager → ITemplateStorage · GetTemplateAsync(templateId)
      ITemplateStorage ⇢ ScheduleManager · Шаблон
      ScheduleManager → ScheduleManager · Пересчитать DayOffset/Time, скопировать дозы и проверить правила
      ScheduleManager ⇢ ScheduleEditorViewModel · Редактируемая копия
    end
    opt [Оператор удаляет шаблон]
      ScheduleEditorViewModel → ScheduleManager · DeleteTemplateAsync(templateId) после подтверждения
      ScheduleManager → ITemplateStorage · DeleteTemplateAsync(templateId)
    end
  end
  Оператор → ScheduleEditorViewModel · Сохранить
  ScheduleEditorViewModel → ScheduleManager · SaveScheduleAndPlanAsync(draft)
  ScheduleManager → IDeviceStorage · GetCellCountAsync() при валидации
  ScheduleManager → ScheduleManager · Проверить минимум 5 минут, порядок дат, дозы и вместимость; назначить CellId
  alt [План валиден]
    ScheduleManager → IScheduleStorage · SaveDraftAsync(plan)
    IScheduleStorage → IScheduleStorage · В транзакции проверить, что прежний черновик не защищён
    alt [Новый ID]
      IScheduleStorage → IScheduleStorage · Заменить прежний черновик и присвоить ID
    [Тот же черновик]
      IScheduleStorage → IScheduleStorage · Заменить порции, сохранив ID
    end
    IScheduleStorage ⇢ ScheduleManager · Commit и ID либо ошибка
    ScheduleManager ⇢ ScheduleEditorViewModel · Сохранённый ID либо ошибка
  [Ошибка проверки]
    ScheduleManager ⇢ ScheduleEditorViewModel · Оставить редактор открытым
  end
end
opt [Сохранить выбранный план как шаблон]
  ScheduleViewModel → ScheduleManager · SaveTemplateAsync(name, scheduleId)
  ScheduleManager → IScheduleStorage · GetScheduleAsync(scheduleId)
  ScheduleManager → ITemplateStorage · SaveTemplateAsync(template)
end
Запись черновика не меняет Active. Отмена редактора сохраняет предыдущие данные. Шаблон хранит даты относительно начала и копии доз.
```

## UC-03 · Установка и начало загрузки

[UC03A.svg](UC03A.svg)

Защита версии · подтверждение установки · начало загрузки и синхронизация

```text
Установить сохранённую версию
Оператор → ScheduleViewModel · Отправить или сверить черновик
ScheduleViewModel → LoadingManager · PrepareLoadingAsync(scheduleId, ct)
LoadingManager → IScheduleStorage · GetScheduleAsync(scheduleId)
IScheduleStorage ⇢ LoadingManager · Schedule?
break [Черновик отсутствует или запись уже закрыта]
  LoadingManager ⇢ ScheduleViewModel · INVALID_DATA
end
LoadingManager → DeviceStateManager / HTTP API · RefreshAsync(ct) → GET_DEVICE_STATE
ref  CMD · GET_DEVICE_STATE. Требуется свежий снимок для текущей сессии.
DeviceStateManager / HTTP API ⇢ LoadingManager · DeviceStateInfo либо отказ
alt [Подтверждён тот же ID в AWAITING_LOADING, LOADING или EXECUTION и версия защищена]
  LoadingManager → LoadingManager · Достаточно для локальной активации
[Снимка нет, конфликт режима или результат прошлого SET не доказан]
  LoadingManager ⇢ ScheduleViewModel · Ошибка либо состояние неопределённо
  opt [Защищённая версия, свежий снимок с другим ID, режим допускает SET]
    ScheduleViewModel → Оператор · Предложить отправить ту же версию; первый SET ещё может выполниться
    alt [Оператор подтверждает]
      ScheduleViewModel → LoadingManager · RetryInstallationAsync(id, observed, ct)
      LoadingManager → IScheduleStorage · Прочитать тот же защищённый Draft
      LoadingManager → DeviceStateManager / HTTP API · Повторный GET_DEVICE_STATE
      DeviceStateManager / HTTP API ⇢ LoadingManager · Свежие mode и scheduleId
      alt [Тот же черновик уже подтверждён новым снимком]
        LoadingManager → LoadingManager · Разрешить локальную активацию без повторной отправки
      [Пара mode/ID совпала с observed и SET допустим]
        LoadingManager → LoadingManager · Разрешить повтор той же защищённой версии
      [Снимок не подтвердил условия повтора]
        LoadingManager ⇢ ScheduleViewModel · Сохранить InstallationPending и показать неопределённость
      end
    [Оператор отказывается]
      ScheduleViewModel ⇢ Оператор · Сохранить InstallationPending, остановить попытку
    end
  end
[Допустима первая отправка]
  LoadingManager → IScheduleStorage · SetInstallationPendingAsync(id, true)
  IScheduleStorage ⇢ LoadingManager · Commit защиты
  LoadingManager → IScheduleStorage · GetScheduleAsync(id): то же расписание после защиты
end
opt [Подготовлена первая или явно разрешённая повторная отправка]
  break [Сессия изменилась или сохранённый план больше не пригоден]
    LoadingManager → IScheduleStorage · Для первой попытки снять защиту, пока SET ещё не отправлен
    LoadingManager ⇢ ScheduleViewModel · Сообщить о недействительности сессии или плана
  end
  LoadingManager → DeviceStateManager / HTTP API · SetScheduleAsync(id, entries, ct)
  ref  CMD · SET_SCHEDULE, только id и пары CellId/AppointmentTime.
  DeviceStateManager / HTTP API → DeviceController · install_schedule(schedule)
  DeviceController → DeviceController · Проверить режим и отсутствие того же ID
  DeviceController → ScheduleManager · validate_schedule(schedule)
  opt [План и режим допустимы]
    DeviceController → CellsController / DeviceTimer · lock_all_cells()
    CellsController / DeviceTimer ⇢ DeviceController · CellOperationResult с фактическими изменениями
  end
  alt [План допустим, замки подтверждены]
    DeviceController → ScheduleManager · set_schedule(schedule)
    DeviceController → DeviceController · _reset_cycle(); create_loading_controller(); AWAITING_LOADING
    ref  SYS02A · план, снимок и события в одной транзакции, изменения прежних замков относятся к прежнему ID.
    DeviceController ⇢ DeviceStateManager / HTTP API · SUCCESS после commit либо ERROR
  [Открытая ячейка, недопустимые параметры или отказ замка]
    opt [Есть фактические изменения либо ошибка замка]
      ref  SYS02A · сохранить реальные изменения старого цикла и диагностическое событие, если память доступна.
    end
    DeviceController ⇢ DeviceStateManager / HTTP API · CELL_OPEN / INVALID_DATA / INVALID_MODE / ERROR
  end
  DeviceStateManager / HTTP API ⇢ LoadingManager · DeviceReply либо транспортная ошибка
  alt [SUCCESS или снимок доказывает установку]
    LoadingManager → LoadingManager · Разрешить локальную активацию
  [Неопределённый ответ]
    LoadingManager → DeviceStateManager / HTTP API · Вновь сверить текущий режим и ID
    DeviceStateManager / HTTP API ⇢ LoadingManager · Совпадение ID подтверждает установку; иначе оставить защиту
  [Определённый отказ]
    alt [Первая отправка]
      LoadingManager → IScheduleStorage · SetInstallationPendingAsync(id, false)
    [Повтор защищённой версии]
      LoadingManager → DeviceStateManager / HTTP API · Повторная сверка. Без доказательства первого SET защита остаётся
    end
  end
end
opt [Установка доказана ответом или снимком]
  LoadingManager → IScheduleStorage · ActivateScheduleAsync(id, replacedAt: null)
  Транзакция переводит старый план в Replaced, новый в Active и снимает защиту. ClosedAt неизвестен, статусы будущих порций сохраняются.
  IScheduleStorage ⇢ LoadingManager · Commit либо отказ локальной записи
  LoadingManager ⇢ ScheduleViewModel · Успех или неопределённость с повторной сверкой
end
Начать загрузку сейчас или позднее
opt [Оператор открывает загрузку]
  ScheduleViewModel → LoadingManager · RefreshDeviceAsync(ct)
  LoadingManager → DeviceStateManager / HTTP API · GET_DEVICE_STATE
  alt [Тот же цикл в AWAITING_LOADING]
    ScheduleViewModel → LoadingManager · BeginLoadingAsync(scheduleId, ct)
    LoadingManager → DeviceStateManager / HTTP API · Сверить ID и режим, StartLoadingAsync(id, ct)
    ref  CMD · START_LOADING. При доступных замках очистить выбор, сохранить прогресс и перейти в LOADING.
    DeviceStateManager / HTTP API → DeviceController · start_loading(schedule_id)
    ref  SYS02A · сохранить согласованный снимок и события.
    DeviceController ⇢ DeviceStateManager / HTTP API · SUCCESS либо отказ
    opt [Старт подтверждён ответом или сверкой]
      LoadingManager → LoadingManager · SynchronizeTimeAsync(LocalTime(), ct)
      LoadingManager → DeviceStateManager / HTTP API · Снова сверить LOADING, SetDeviceTimeAsync(currentTime, ct)
      ref  CMD · SET_DEVICE_TIME, currentTime без scheduleId.
      DeviceStateManager / HTTP API → DeviceController · set_device_time(current_time)
      DeviceController → CellsController / DeviceTimer · set_time(current_time)
      ref  SYS02A · time_synchronized=true, сохранить снимок.
      DeviceStateManager / HTTP API ⇢ LoadingManager · При потере ответа проверить изменение false → true в том же цикле
    end
    LoadingManager ⇢ ScheduleViewModel · Итог или предупреждение
    ScheduleViewModel → LoadingManager · Повторно получить свежий снимок для решения об открытии окна
  [Тот же цикл уже в LOADING]
    ScheduleViewModel → ScheduleViewModel · Открыть загрузку по свежему снимку
  [Другое или неизвестное состояние]
    ScheduleViewModel ⇢ Оператор · Оставить экран расписания и сообщить результат
  end
  opt [Актуальный снимок подтверждает LOADING и тот же ID]
    ScheduleViewModel → Оператор · Показать LoadingView. Ручная синхронизация доступна, если часы не подтверждены
    ref  UC03B · заполнение ячеек.
  end
end
```

## UC-03 · Последовательная загрузка ячеек

[UC03B.svg](UC03B.svg)

Выбор и доступ к ячейке · прогресс устройства · отдельное подтверждение оператора

```text
loop [Выбор, назад, далее или пропуск порции]
  Оператор → LoadingViewModel · Выбрать порцию
  LoadingViewModel → LoadingManager · SelectEntryAsync(entryId, ct)
  LoadingManager → IScheduleStorage · GetIntakeEntryAsync(entryId) и GetCurrentScheduleAsync()
  LoadingManager → DeviceStateManager / HTTP API · Свежий GET_DEVICE_STATE
  alt [Активная порция, тот же цикл и LOADING]
    opt [Выбор на устройстве ещё не совпадает]
      LoadingManager → DeviceStateManager / HTTP API · SelectLoadingCellAsync(scheduleId, cellId, ct)
      ref  CMD · SELECT_LOADING_CELL. Проверка принадлежности ячейки плану и замков.
      DeviceStateManager / HTTP API → DeviceController · select_loading_cell(schedule_id, cell_id)
      DeviceController → CellsController / CellsLoadingController · select_loading_cell(cell_id)
      CellsController / CellsLoadingController ⇢ DeviceController · CellOperationResult
      ref  SYS02A · снимок выбора и фактические изменения замков.
    end
    LoadingManager ⇢ LoadingViewModel · Успех или фактический отказ
  [Цикл изменился, порция без ячейки или снимок недоступен]
    LoadingManager ⇢ LoadingViewModel · Сообщить о невозможности выбора
  end
  opt [Выбор подтверждён]
    Оператор → PhysicalDeviceInterface / Detector · push_button()
    PhysicalDeviceInterface / Detector → DeviceController · receive_physical_event(BUTTON_PRESSED)
    DeviceController → CellsController / CellsLoadingController · unlock_selected_cell()
    CellsController / CellsLoadingController ⇢ DeviceController · CellOperationResult
    ref  SYS02A · фактические изменения до индикатора.
    Оператор → PhysicalDeviceInterface / Detector · open_unlocked_cell(cell_id)
    critical [Открытие и датчик под общей RLock]
      PhysicalDeviceInterface / Detector → DeviceController · can_open_cell(cell_id)
      alt [Допущена выбранная разблокированная ячейка]
        PhysicalDeviceInterface / Detector → PhysicalDeviceInterface / Detector · PhysicalDevice.simulate_cell_opening(cell_id)
        opt [Крышка физически открыта]
          PhysicalDeviceInterface / Detector → DeviceController · receive_physical_event(OPENED_UNLOCKED_CELL)
          DeviceController → CellsController / CellsLoadingController · on_cell_opened(cell_id, execution=False); cell_open_register(cell_id)
          ref  SYS02A · CELL_OPENED и прогресс загрузки.
        end
      [Доступ отклонён]
        PhysicalDeviceInterface / Detector ⇢ Оператор · Крышка остаётся закрытой
      end
    end
    opt [Крышка открыта]
      Оператор → PhysicalDeviceInterface / Detector · Поместить порцию и close_unlocked_cell(cell_id)
      PhysicalDeviceInterface / Detector → PhysicalDeviceInterface / Detector · simulate_cell_closing(cell_id)
      PhysicalDeviceInterface / Detector → DeviceController · receive_physical_event(CLOSED_UNLOCKED_CELL)
      DeviceController → CellsController / CellsLoadingController · on_cell_closed(cell_id) → lock_cell(cell_id)
      ref  SYS02A · CELL_CLOSED и фактические изменения; при отказе DEVICE_ERROR, если запись доступна.
    end
    ref  SYS02B · commit → MarkStale → EventsReceived → App/MainViewModel → LoadingViewModel.RequestRefresh().
    LoadingViewModel → LoadingManager · GetLoadingProgressAsync(scheduleId, ct)
    LoadingManager → DeviceStateManager / HTTP API · Сверить открытые ячейки и текущий выбор
    LoadingManager → IScheduleStorage · GetLoadingConfirmationsAsync(scheduleId)
    LoadingManager ⇢ LoadingViewModel · LoadingProgress
    opt [Оператор явно подтверждает заполнение]
      LoadingViewModel → LoadingManager · ConfirmLoadedAsync(entryId, ct)
      LoadingManager → IScheduleStorage · GetIntakeEntryAsync(entryId)
      LoadingManager → DeviceStateManager / HTTP API · Новый GET_DEVICE_STATE
      alt [Тот же LOADING, открытие зарегистрировано, ячейка LOCKED]
        LoadingManager → IScheduleStorage · ConfirmLoadedAsync(entryId)
        LoadingManager ⇢ LoadingViewModel · Запись подтверждена
      [Условия не выполнены]
        LoadingManager ⇢ LoadingViewModel · Показать причину, сохранить прежние подтверждения
      end
    end
  end
end
Навигация может инициировать новый выбор. Пропуск не подтверждает заполнение.
ref  UC03C · завершение или отмена загрузки.
```

## UC-03 · Завершение загрузки и цикла

[UC03C.svg](UC03C.svg)

Завершение и отмена загрузки · закрытие цикла с неизвестным ClosedAt

```text
Завершение либо отмена загрузки
alt [Оператор завершает загрузку]
  Оператор → LoadingViewModel / ScheduleViewModel · Завершить загрузку
  LoadingViewModel / ScheduleViewModel → LoadingManager · GetLoadingProgressAsync(scheduleId, ct)
  LoadingManager → DeviceStateManager / HTTP API · Свежий GET_DEVICE_STATE
  LoadingManager → IScheduleStorage · GetLoadingConfirmationsAsync(id)
  LoadingManager ⇢ LoadingViewModel / ScheduleViewModel · Снимок и локальные подтверждения
  break [Синхронизация часов не подтверждена]
    LoadingViewModel / ScheduleViewModel ⇢ Оператор · Показать требование синхронизации, остановить завершение
  end
  opt [Загрузка неполная]
    LoadingViewModel / ScheduleViewModel → Оператор · Запросить отдельное подтверждение
    break [Оператор отказывается]
      LoadingViewModel / ScheduleViewModel ⇢ Оператор · Остаться в LOADING без отправки команды
    end
  end
  LoadingViewModel / ScheduleViewModel → LoadingManager · CompleteLoadingAsync(id, allowIncomplete, ct)
  LoadingManager → DeviceStateManager / HTTP API · Повторная сверка ID, LOADING и синхронизации
  LoadingManager → IScheduleStorage · GetCurrentScheduleAsync() и подтверждения
  alt [Уже подтверждён EXECUTION этого цикла]
    LoadingManager ⇢ LoadingViewModel / ScheduleViewModel · Успех без команды
  [Проверки пройдены]
    LoadingManager → DeviceStateManager / HTTP API · CompleteLoadingAsync(id, ct)
    ref  CMD · COMPLETE_LOADING, без allowIncomplete.
    DeviceStateManager / HTTP API → DeviceController · complete_loading(schedule_id)
    DeviceController → CellsController / ScheduleManager · lock_all_cells()
    alt [Замки подтверждены]
      DeviceController → DeviceController · clear_selection(); destroy_loading_controller(); EXECUTION
      ref  SYS02A · записать снимок и события до SUCCESS.
    [Открытая крышка или частичный отказ]
      ref  SYS02A · сохранить фактические изменения, режим не менять.
    end
    DeviceStateManager / HTTP API ⇢ LoadingManager · Ответ или неопределённость; сверить EXECUTION при потере ответа
    LoadingManager ⇢ LoadingViewModel / ScheduleViewModel · Наблюдаемый итог
  [Условия не выполнены]
    LoadingManager ⇢ LoadingViewModel / ScheduleViewModel · Сообщить о необходимости сверки, часов или подтверждения
  end
[Оператор отменяет загрузку]
  Оператор → LoadingViewModel / ScheduleViewModel · Отменить загрузку
  LoadingViewModel / ScheduleViewModel → LoadingManager · CancelLoadingAsync(scheduleId, ct)
  LoadingManager → DeviceStateManager / HTTP API · Свежий GET_DEVICE_STATE
  alt [Тот же цикл уже в AWAITING_LOADING]
    LoadingManager ⇢ LoadingViewModel / ScheduleViewModel · Успех без команды
  [Тот же цикл в LOADING]
    LoadingManager → DeviceStateManager / HTTP API · CancelLoadingAsync(id, ct)
    ref  CMD · CANCEL_LOADING. Проверить режим, ID и замки.
    DeviceStateManager / HTTP API → DeviceController · cancel_loading(schedule_id)
    DeviceController → CellsController / ScheduleManager · lock_all_cells()
    alt [Замки подтверждены]
      DeviceController → DeviceController · clear_selection(); time_synchronized=false; AWAITING_LOADING
      ref  SYS02A · сохранить открытия и прогресс. Локальные подтверждения сохраняются.
    [Замок отказал или крышка открыта]
      ref  SYS02A · сохранить реальные изменения при наличии, переход отменяется.
    end
    DeviceStateManager / HTTP API ⇢ LoadingManager · Ответ либо сверка AWAITING_LOADING
    LoadingManager ⇢ LoadingViewModel / ScheduleViewModel · Итог отмены
  [Другой режим или цикл]
    LoadingManager ⇢ LoadingViewModel / ScheduleViewModel · Отказ
  end
end
Явное закрытие текущего расписания
Оператор → LoadingViewModel / ScheduleViewModel · Завершить расписание
LoadingViewModel / ScheduleViewModel → LoadingManager · FinishScheduleAsync(scheduleId, ct)
LoadingManager → IScheduleStorage · Сверить локальный активный план
LoadingManager → DeviceStateManager / HTTP API · Сверить состояние устройства
alt [Тот же ID, режим EXECUTION или AWAITING_LOADING]
  LoadingManager → DeviceStateManager / HTTP API · FinishScheduleAsync(id, ct)
  ref  CMD · FINISH_SCHEDULE. Закрытые и заблокированные ячейки обязательны.
  DeviceStateManager / HTTP API → DeviceController · finish_schedule(schedule_id)
  DeviceController → CellsController / ScheduleManager · lock_all_cells()
  alt [Замки подтверждены]
    DeviceController → CellsController / ScheduleManager · finish_schedule(schedule_id)
    DeviceController → DeviceController · Сбросить цикл и установить IDLE
    ref  SYS02A · удалить текущий план, сохранить снимок и события одной транзакцией.
    DeviceController ⇢ DeviceStateManager / HTTP API · SUCCESS после commit либо ERROR
  [Крышка открыта или замок отказал]
    DeviceController ⇢ DeviceStateManager / HTTP API · CELL_OPEN либо ERROR с фактическими изменениями
  end
  DeviceStateManager / HTTP API ⇢ LoadingManager · Ответ. При неопределённости сверить IDLE
[Уже подтверждён IDLE]
  LoadingManager → LoadingManager · Согласовать локальное закрытие без новой команды
[Другое состояние или результат не доказан]
  LoadingManager ⇢ LoadingViewModel / ScheduleViewModel · Сообщить об отказе либо неопределённости
end
opt [Завершение подтверждено]
  LoadingManager → IScheduleStorage · FinishScheduleAsync(id, closedAt: null)
  alt [Локальный commit успешен]
    IScheduleStorage ⇢ LoadingManager · Finished, история сохранена
    LoadingManager ⇢ LoadingViewModel / ScheduleViewModel · Успех
  [Ошибка локальной записи]
    LoadingManager ⇢ LoadingViewModel / ScheduleViewModel · Цикл на устройстве закрыт; повторить сверку для записи истории
  end
end
При неизвестном ClosedAt будущие порции могут сохранить Unknown. Обычный переход не присваивает им Cancelled.
```

## UC-04 · Получение доступа к порции

[UC04.svg](UC04.svg)

Автономный доступ · общий RLock · циклический выбор доступных ячеек

```text
Предоставить доступ
Получатель → PhysicalDeviceInterface · push_button()
critical [Одна общая state_lock]
  PhysicalDeviceInterface → PhysicalEventsDetector · detect_pushing_button()
  PhysicalEventsDetector → DeviceController · receive_physical_event(BUTTON_PRESSED)
  DeviceController → DeviceController · pushing_button_processing()
  alt [Ожидается своевременное подтверждение пароля]
    ref  UC01B · ack_hardware_accept(), приоритет перед доступом к ячейке.
  [Режим LOADING]
    ref  UC03B · разблокировка выбранной ячейки загрузки.
  [EXECUTION и _execution_ready()]
    Допуск проверяет хранение, синхронизацию, наступившие порции, физические состояния и порядок очереди.
    DeviceController → CellsController · unlock_next_available_cell()
    alt [Крышка открыта или очередь пуста]
      CellsController ⇢ DeviceController · CellOperationResult(false, [], CELL_OPEN / INVALID_DATA)
    [Допуск подтверждён]
      CellsController → CellsController · Выбрать голову или следующую по модулю
      opt [Предыдущая закрытая ячейка отличается от целевой]
        CellsController → PhysicalDevice · lock_cell(previous)
        PhysicalDevice ⇢ CellsController · bool
        break [Предыдущий замок не подтвердился]
          CellsController → CellsController · restore_execution_selection()
          CellsController ⇢ DeviceController · Ошибка блокировки с фактическими changes
        end
      end
      CellsController → PhysicalDevice · unlock_cell(target), если ещё LOCKED
      PhysicalDevice ⇢ CellsController · bool
      CellsController → CellsController · restore_execution_selection()
      CellsController ⇢ DeviceController · CellOperationResult(success, changes, error, failed_cell_id)
      Если целевая разблокировка не удалась, уже выполненная блокировка предыдущей сохраняется в changes.
    end
    ref  SYS02A · сохранить фактические изменения. При отказе замка добавить DEVICE_ERROR с failed_cell_id, если известен.
    alt [Доступ предоставлен и запись прошла]
      DeviceController → PhysicalDevice · flashing_allow_led()
    [Отказ]
      DeviceController → PhysicalDevice · flashing_disable_led()
    end
  [Остальные режимы либо контроль доступа не пройден]
    DeviceController → PhysicalDevice · flashing_disable_led()
  end
end
Физическое открытие и закрытие
Получатель → PhysicalDeviceInterface · open_unlocked_cell(cell_id)
critical [Открытие и событие датчика под общей state_lock]
  PhysicalDeviceInterface → PhysicalEventsDetector · can_open_cell(cell_id)
  PhysicalEventsDetector → DeviceController · can_open_cell(cell_id)
  DeviceController ⇢ PhysicalEventsDetector · Допуск по выбору, UNLOCKED, расписанию, режиму, времени и очереди
  PhysicalEventsDetector ⇢ PhysicalDeviceInterface · bool
  opt [Предварительный допуск есть]
    PhysicalDeviceInterface → PhysicalDevice · simulate_cell_opening(cell_id)
    PhysicalDevice ⇢ PhysicalDeviceInterface · bool
  end
  alt [Физическое открытие успешно]
    PhysicalDeviceInterface → PhysicalEventsDetector · detect_opening_unlocked_cell(cell_id)
    PhysicalEventsDetector → DeviceController · receive_physical_event(OPENED_UNLOCKED_CELL)
    DeviceController → CellsController · on_cell_opened(cell_id, execution=True)
    CellsController → CellsController · Зафиксировать открытие и перенести ячейку в хвост, в том числе при повторном открытии
    ref  SYS02A · CELL_OPENED и снимок очереди. При ошибке записи физический факт уже произошёл.
  [Предварительная проверка или открытие не прошли]
    PhysicalDeviceInterface ⇢ Получатель · Действие отклонено
  end
end
opt [Крышка физически открыта]
  Получатель → PhysicalDeviceInterface · close_unlocked_cell(cell_id)
  critical [Закрытие, датчик и блокировка под общей state_lock]
    PhysicalDeviceInterface → PhysicalDevice · simulate_cell_closing(cell_id)
    opt [OPENED → UNLOCKED]
      PhysicalDeviceInterface → PhysicalEventsDetector · detect_closing_unlocked_cell(cell_id)
      PhysicalEventsDetector → DeviceController · receive_physical_event(CLOSED_UNLOCKED_CELL)
      DeviceController → CellsController · on_cell_closed(cell_id, execution=True)
      CellsController → PhysicalDevice · lock_cell(cell_id)
      PhysicalDevice ⇢ CellsController · bool
      CellsController → CellsController · restore_execution_selection()
      alt [Замок LOCKED]
        CellsController ⇢ DeviceController · Выбор None. Следующая кнопка начнёт с головы
        ref  SYS02A · CELL_CLOSED и CELL_LOCKED.
      [Замок не подтверждён]
        CellsController ⇢ DeviceController · Согласованный фактический выбор и CellOperationResult
        ref  SYS02A · CELL_CLOSED, фактические изменения и DEVICE_ERROR.
        DeviceController → PhysicalDevice · flashing_disable_led()
      end
    end
  end
end
Переключение само по себе не перестраивает очередь. Ранее открытые порции остаются доступны. После открытия всех ячеек режим сохраняется.
```

## UC-05 · Просмотр истории и статистики

[UC05.svg](UC05.svg)

Локальная история и детали · признаки доступа и ручные фактические статусы

```text
loop [Открытие экрана или применение фильтра]
  Оператор → StatisticsViewModel · Выбрать период, расписание, препарат
  StatisticsViewModel → StatisticsManager · GetStatisticsAsync(filter)
  StatisticsManager → IScheduleStorage · ReadHistoryAsync(filter)
  IScheduleStorage ⇢ StatisticsManager · Порции и ActualStatus
  opt [Хотя бы у одной порции назначена ячейка]
    StatisticsManager → IEventStorage · ReadEventsAsync(filter.ScheduleId, null)
    IEventStorage ⇢ StatisticsManager · Один пакет событий
  end
  StatisticsManager → StatisticsManager · Сгруппировать по (ScheduleId, CellId) и сортировать по OccurredAt, EventId
  StatisticsManager → StatisticsManager · Describe(entry, events, now): детали для каждой строки
  StatisticsManager → StatisticsManager · Для доступа учесть только CELL_OPENED в EXECUTION. Найти первое и повторные открытия и отклонение
  StatisticsManager → StatisticsManager · Агрегировать наступившие порции без Cancelled. History включает детали будущих и отменённых порций
  StatisticsManager ⇢ StatisticsViewModel · StatisticsResult(Summary, Daily, ByMedication, History)
  StatisticsViewModel ⇢ Оператор · История и агрегаты
end
opt [Выбор строки истории]
  Оператор → StatisticsViewModel · SelectedRow = строка
  StatisticsViewModel → StatisticsViewModel · SetDetails(value) из History
  StatisticsViewModel ⇢ Оператор · Состав, план, факт и события
end
opt [Явно обновить выбранную порцию]
  Оператор → StatisticsViewModel · RefreshDetailsCommand
  StatisticsViewModel → StatisticsManager · GetIntakeDetailsAsync(entryId)
  StatisticsManager → IScheduleStorage · GetIntakeEntryAsync(entryId) и GetScheduleAsync(scheduleId)
  opt [Исторический цикл и назначенная ячейка]
    StatisticsManager → IEventStorage · ReadEventsAsync(scheduleId, cellId)
    IEventStorage ⇢ StatisticsManager · События порции
  end
  StatisticsManager ⇢ StatisticsViewModel · IntakeDetails либо ошибка недоступной порции
  StatisticsViewModel ⇢ Оператор · Обновлённые детали
end
opt [Ручное уточнение, статус порции допускает изменение]
  Оператор → StatisticsViewModel · UpdateStatusCommand (Unknown, Taken, NotTaken)
  StatisticsViewModel → ScheduleManager · UpdateActualStatusAsync(entryId, status) · scheduleId по умолчанию null
  ScheduleManager → IScheduleStorage · UpdateActualStatusAsync(entryId, status)
  IScheduleStorage ⇢ ScheduleManager · Запись либо ошибка
  StatisticsViewModel → StatisticsManager · Повторить расчёт по применённому фильтру
end
Событие открытия свидетельствует о доступе. Статистика по препаратам суммирует плановые таблетки из порций соответствующего статуса.
```

## SYS-01 · Автономное исполнение расписания

[SYS01.svg](SYS01.svg)

Автономный тик 0,5 с · очередь и уведомления сохраняются до физического сигнала

```text
loop [Периодический тик, пока поток запущен]
  DeviceTimer → DeviceController · on_timer_tick()
  critical [state_lock]
    alt [Есть расписание, память доступна и режим EXECUTION или AWAITING_LOADING]
      DeviceController → DeviceTimer · get_time()
      DeviceTimer ⇢ DeviceController · Виртуальное календарное время
      DeviceController → ScheduleManager · get_due_entries(current_time)
      ScheduleManager ⇢ DeviceController · Наступившие порции в порядке расписания
      alt [EXECUTION, проверка _execution_ready(due_ids) пройдена]
        DeviceController → DeviceController · Запомнить прежнюю очередь и отметки
        loop [Каждая наступившая порция]
          DeviceController → CellsController · add_available_cell(cell_id)
          CellsController ⇢ DeviceController · Изменилась ли очередь
          opt [Ячейку ещё не открывали и уведомления не было]
            DeviceController → DeviceController · make_event(INTAKE_DUE, {cellId}); добавить в notified_cells
          end
        end
        opt [Очередь или уведомления изменились]
          ref  SYS02A · _save_tick(events) сохраняет снимок и события атомарно.
          alt [Commit успешен и есть новые INTAKE_DUE]
            DeviceController → PhysicalDevice · signal_intake_due()
          [Ошибка записи]
            DeviceController → DeviceController · _save_tick пытается записать STORAGE_ERROR; finally восстанавливает очередь и notified_cells
          end
        end
      [AWAITING_LOADING и первый приём наступил]
        opt [loading_required_notified == false]
          DeviceController → DeviceController · Установить отметку; make_event(LOADING_REQUIRED, None)
          ref  SYS02A · _save_tick(events), при отказе откатить отметку.
        end
      [EXECUTION, проверка согласованности не пройдена]
        DeviceController → DeviceController · При выявленном рассогласовании заблокировать новый доступ и попытаться записать STATE_MISMATCH
      end
    [Другой режим, нет плана либо память помечена недоступной]
      DeviceController → DeviceController · Завершить тик
    end
  end
  DeviceController ⇢ DeviceTimer · Возврат
end
Новые наступившие ячейки добавляются перед уже открывавшимися, повтор не меняет очередь. Таймер не разблокирует замки. Длительный отказ записи может приостановить доступ.
```

## SYS-02 · Регистрация событий устройства

[SYS02A.svg](SYS02A.svg)

Согласованное хранение снимка и событий · SQLite устройства

```text
group [Одна операция режима, таймера или физического действия]
  opt [Есть внешние события]
    DeviceController → DeviceController · make_event(event_type, data) с occurred_at, schedule_id и device_mode
  end
  DeviceController → MemoryDriver · transaction() под state_lock → BEGIN IMMEDIATE
  opt [Переход изменил текущее расписание]
    DeviceController → ScheduleManager · write_schedule()
    ScheduleManager → MemoryDriver · write_schedule(schedule) либо delete_schedule()
  end
  DeviceController → MemoryDriver · write_runtime_state(snapshot)
  loop [Для каждого внешнего DeviceEvent]
    DeviceController → EventJournal · register_event(event)
    EventJournal → MemoryDriver · append_event(event)
    MemoryDriver ⇢ EventJournal · SQLite event_id
    EventJournal ⇢ DeviceController · event_id
  end
  alt [Запись успешна]
    DeviceController → MemoryDriver · Выход из контекста транзакции → commit
  [Ошибка записи]
    DeviceController → MemoryDriver · Выход из контекста с исключением → rollback
  end
end
opt [Запись не подтверждена]
  alt [Тик]
    ref  SYS01 · восстановить очередь/отметки, при возможности зарегистрировать ошибку.
  [Переход режима или физическое действие]
    DeviceController → DeviceController · Восстановить предыдущее логическое состояние для перехода, сверить физические замки
    DeviceController → MemoryDriver · Попытаться сохранить фактические изменения и STORAGE_ERROR
    Физические действия не откатываются SQLite. Длительный сбой может оставить последний факт вне снимка и запретить новый доступ.
  end
end
Событие остаётся в журнале до ACK. Идентификатор назначает SQLite AUTOINCREMENT. Доставку инициирует клиент.
ref  SYS02B · GET_EVENTS и ACKNOWLEDGE_EVENTS.
```

## SYS-02 · Получение и подтверждение событий

[SYS02B.svg](SYS02B.svg)

Пакет до 100 событий · дедупликация по PK · ACK после локального commit

```text
loop [Сессия совпадает по экземпляру, цикл не отменён]
  EventsReceiver → IApiDeviceClient · GetEventsAsync(100, ct)
  ref  CMD · GET_EVENTS, проверка сессии и GetEventsCommandExecutor.
  IApiDeviceClient → Исполнители · CMD · GET_EVENTS(limit)
  Исполнители · CMD → EventJournal / MemoryDriver · get_pending_events(limit) → read_pending_events(limit), по event_id
  EventJournal / MemoryDriver ⇢ Исполнители · CMD · События без удаления
  Исполнители · CMD ⇢ IApiDeviceClient · SUCCESS(events)
  IApiDeviceClient ⇢ EventsReceiver · DeviceReply(events) или иной исход
  alt [SUCCESS, непустой пакет и сессия всё ещё текущая]
    EventsReceiver → IEventStorage / EF Core · SaveEventsAsync(batch)
    IEventStorage / EF Core → IEventStorage / EF Core · Транзакция: прочитать известные PK, добавить уникальные события
    opt [Поздний CELL_OPENED в EXECUTION подтверждает доступ до известного ClosedAt]
      IEventStorage / EF Core → IEventStorage / EF Core · Обновить соответствующий Cancelled до Unknown
    end
    alt [Локальный commit успешен]
      IEventStorage / EF Core ⇢ EventsReceiver · added: только новые записи, возможно пустой список
      break [Отмена или замена экземпляра сессии после commit]
        EventsReceiver → EventsReceiver · Завершить текущий опрос, ACK не отправлять
      end
      EventsReceiver → DeviceStateManager · MarkStale() для любого сохранённого непустого пакета
      DeviceStateManager → DeviceStateManager · Увеличить поколение снимка и выставить IsStale
      opt [added.Count > 0]
        EventsReceiver → App / MainViewModel · EventsReceived(added)
        App / MainViewModel → App / MainViewModel · Поставить обновление в Dispatcher с проверкой сессии
      end
      opt [Сессия всё ещё текущая и нет отмены]
        EventsReceiver → IApiDeviceClient · AcknowledgeEventsAsync(distinct IDs всего batch, ct)
        ref  CMD · ACKNOWLEDGE_EVENTS, проверка сессии.
        IApiDeviceClient → Исполнители · CMD · ACKNOWLEDGE_EVENTS(eventIds)
        Исполнители · CMD → EventJournal / MemoryDriver · acknowledge_events(event_ids)
        EventJournal / MemoryDriver → EventJournal / MemoryDriver · Транзакция: acknowledge_event(id) для каждого ID
        EventJournal / MemoryDriver ⇢ Исполнители · CMD · Commit; повтор допустим
        Исполнители · CMD ⇢ IApiDeviceClient · Код ACK
        IApiDeviceClient ⇢ EventsReceiver · Ответ либо транспортная ошибка
      end
    [Сохранение не удалось]
      IEventStorage / EF Core ⇢ EventsReceiver · Rollback; ACK не отправлять
    end
  [SUCCESS, пакет пуст]
    EventsReceiver → EventsReceiver · Пауза без MarkStale и ACK
  [Ошибка сети, BUSY, доменный отказ или отмена]
    EventsReceiver → EventsReceiver · Обработать исход, при отмене выйти
  end
  alt [INVALID_TOKEN на GET или ACK для текущей сессии]
    EventsReceiver → AuthenticationManager / SessionContext · InvalidateSessionAsync(session)
    AuthenticationManager / SessionContext → AuthenticationManager / SessionContext · Сравнить Session по экземпляру; очистить только совпавшую
    При отказе записи в SQLite отвергнутая сессия всё равно удаляется из SessionContext. Ошибка очистки БД журналируется.
    AuthenticationManager / SessionContext ⇢ EventsReceiver · Аннулирована либо уже заменена
    opt [Совпавший экземпляр был очищен]
      AuthenticationManager / SessionContext → App / MainViewModel · SessionChanged → сверка polling через Dispatcher
    end
    EventsReceiver → EventsReceiver · Завершить цикл
  [Прочие исходы, сессия актуальна]
    EventsReceiver → App / MainViewModel · SynchronizationStatusChanged при смене статуса
    EventsReceiver → EventsReceiver · Пауза 2 с штатно или 5 с при ошибке, до отмены
  end
end
Потерянный ACK допускает повтор пакета с прежними ID. Остановка после commit не удаляет локальные записи, события прошлых циклов не подменяют снимок.
```
