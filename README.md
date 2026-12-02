# MedicationSystem

Учебная локальная система учёта расписания лекарств на .NET 10: ASP.NET Core API с SQLite, Razor Pages клиент и отдельный HTTP-эмулятор устройства.

## Требования

- .NET 10 SDK (`dotnet --list-sdks`)
- NuGet доступен при первом `dotnet restore`
- Современный браузер

SQLite входит в зависимости приложения. Отдельная установка SQLite и Docker не нужны.

## Установка .NET 10 SDK

В Windows PowerShell с установленным WinGet:

```powershell
winget install --id Microsoft.DotNet.SDK.10 --exact --source winget
```

В Ubuntu, если версия системы предоставляет пакет .NET 10:

```bash
sudo apt-get update
sudo apt-get install -y dotnet-sdk-10.0
```

Для других Linux-дистрибутивов и macOS используйте [официальную страницу установки .NET 10](https://learn.microsoft.com/dotnet/core/install/). После установки откройте новый терминал и проверьте `dotnet --list-sdks`.

## Сборка и тесты

Из корня решения:

```bash
dotnet restore MedicationSystem.sln
dotnet build MedicationSystem.sln -m:1
dotnet test MedicationSystem.sln
```

## Запуск локально

Откройте три терминала в корне проекта и запустите процессы отдельно:

```bash
ASPNETCORE_ENVIRONMENT=Development Seed__Enabled=true ASPNETCORE_URLS=http://127.0.0.1:5100 dotnet run --no-launch-profile --project src/MedicationSystem.Server
```

```bash
ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://127.0.0.1:5101 dotnet run --no-launch-profile --project src/MedicationSystem.Client
```

```bash
ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://127.0.0.1:5102 dotnet run --no-launch-profile --project src/MedicationSystem.DeviceSimulator
```

Откройте клиент на [http://127.0.0.1:5101](http://127.0.0.1:5101), эмулятор — на [http://127.0.0.1:5102](http://127.0.0.1:5102). Сервер проверяется по адресу [http://127.0.0.1:5100/health](http://127.0.0.1:5100/health). Сервер автоматически применяет EF Core migrations и создаёт демо-данные при первом запуске на пустой базе с `Seed__Enabled=true`.

Демо-учётные записи:

| Роль | Телефон | Пароль |
|---|---|---|
| Врач | `+70000000001` | `doctor123` |
| Медсестра | `+70000000002` | `nurse123` |
| Пациент | `+70000000003` | `patient123` |
| Врач 2 | `+70000000004` | `doctor456` |
| Медсестра 2 | `+70000000005` | `nurse456` |
| Пациент 2 | `+70000000006` | `patient456` |

## Заполнить базу тестовыми пользователями

Из корня проекта выполните:

```bash
./scripts/seed-test-users.sh
```

Скрипт применит миграции и повторяемый Development seed к `src/MedicationSystem.Server/medications.db`, затем завершится, не оставляя сервер запущенным. Чтобы использовать отдельную базу, передайте путь:

```bash
./scripts/seed-test-users.sh /tmp/medication-test.db
```

Скрипт не удаляет базу и существующие записи. Демо-учётки: врач `+70000000001` / `doctor123`, медсестра `+70000000002` / `nurse123`, пациент `+70000000003` / `patient123`, а также второй набор с суффиксами `456` из таблицы выше.

## Локальные секреты и настройки

В демонстрационном запуске используются локальные ключи по умолчанию. Чтобы задать собственные Development-секреты и хранить их вне исходников, выполните в PowerShell:

```powershell
$jwtBytes = New-Object byte[] 48
$deviceBytes = New-Object byte[] 48
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
$rng.GetBytes($jwtBytes)
$rng.GetBytes($deviceBytes)
$rng.Dispose()
$jwtKey = [Convert]::ToBase64String($jwtBytes)
$deviceKey = [Convert]::ToBase64String($deviceBytes)
dotnet user-secrets set "Jwt:SigningKey" $jwtKey --project src/MedicationSystem.Server
dotnet user-secrets set "Device:MachineKey" $deviceKey --project src/MedicationSystem.Server
dotnet user-secrets set "Device:MachineKey" $deviceKey --project src/MedicationSystem.DeviceSimulator
```

User Secrets настроены отдельно для сервера и эмулятора; оба процесса читают один и тот же ключ устройства. В Linux/macOS вместо User Secrets можно экспортировать `Jwt__SigningKey` и одинаковый `Device__MachineKey` в окружение процессов.

Порты и адреса задаются через `ASPNETCORE_URLS`, адрес API клиента — `ApiBaseUrl`, адреса сервера/эмулятора — `Simulator:BaseUrl` и `ServerUrl`. Путь базы по умолчанию — `src/MedicationSystem.Server/medications.db`; для другого пути задайте `ConnectionStrings__MedicationSystem="Data Source=/полный/путь/medications.db"`. Часовой пояс и интервалы тика, опроса уведомлений и тайм-аутов можно настраивать переменными окружения.

Для полного примера работы с шаблоном, загрузкой и приёмом смотрите [src/README.md](src/README.md). HTTP-маршруты и контракты описаны в [docs/api.md](docs/api.md), ограничения и проверенные сценарии — в [docs/implementation-notes.md](docs/implementation-notes.md).

## Локальная база

В штатном запуске SQLite файл создаётся в каталоге сервера: `src/MedicationSystem.Server/medications.db`. Чтобы сбросить тестовую базу, остановите сервер и вручную удалите этот файл вместе с `medications.db-*` из того же каталога. Удаление необратимо; демо-данные появятся снова при следующем запуске с `Seed__Enabled=true`.

Вне локальной разработки задайте собственные `Jwt__SigningKey` и `Device__MachineKey`, замените демо-пароли и не публикуйте Development endpoints.

Часовой пояс сервера настраивается через `TimeZone__Id` (например, `Europe/Moscow`; пустое значение использует часовой пояс ОС). Интервалы можно менять без исходников: `Scheduling__TickMilliseconds`, `Notifications__PollingMilliseconds`, `DeviceCommandTimeoutSeconds`, `DeviceCommandTimeoutCheckMilliseconds`, `Simulator__HttpTimeoutSeconds` и `Simulator__CommandTimeoutSeconds`.
