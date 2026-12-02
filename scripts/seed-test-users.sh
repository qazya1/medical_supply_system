#!/usr/bin/env bash
set -euo pipefail

repo_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)"
server_project="$repo_dir/src/MedicationSystem.Server/MedicationSystem.Server.csproj"

if [[ "${1:-}" == "-h" || "${1:-}" == "--help" ]]; then
    cat <<'HELP'
Заполняет SQLite тестовыми пользователями и демо-данными через Development seed.

Использование:
  ./scripts/seed-test-users.sh [путь-к-базе]

Без аргумента используется база приложения:
  src/MedicationSystem.Server/medications.db

Скрипт применяет EF Core migrations, добавляет отсутствующие demo-учётки,
не удаляет существующие записи и завершает работу, не запуская HTTP-сервер.
HELP
    exit 0
fi

db_path="${1:-$repo_dir/src/MedicationSystem.Server/medications.db}"
if [[ "$db_path" != /* ]]; then
    db_path="$repo_dir/$db_path"
fi
mkdir -p -- "$(dirname -- "$db_path")"
db_path="$(cd -- "$(dirname -- "$db_path")" && pwd)/$(basename -- "$db_path")"

if ! command -v dotnet >/dev/null 2>&1; then
    echo "Не найден .NET SDK 10. Установите .NET 10 и повторите запуск." >&2
    exit 1
fi

echo "Заполняю тестовую базу: $db_path"
ASPNETCORE_ENVIRONMENT=Development \
Seed__Enabled=true \
Seed__Only=true \
Logging__LogLevel__Default=Warning \
ConnectionStrings__MedicationSystem="Data Source=$db_path" \
dotnet run --project "$server_project" --no-launch-profile

echo "Готово. Тестовые пользователи и demo-данные записаны в базу."
