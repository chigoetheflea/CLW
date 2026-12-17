# Codex Monitor

Codex Monitor — настольное приложение Windows для мониторинга лимитов Codex. Техническое окно показывает состояние подключения, тариф, группы лимитов, расход, остаток и время сброса.

## Требования

- Для разработки нужны Windows x64, .NET SDK 10 и PowerShell. При первой сборке и публикации могут скачиваться пакеты из NuGet.
- Для запуска автономной сборки нужен Windows x64. Поддерживаемые Microsoft редакции и версии Windows 10 и 11 перечислены в [таблице совместимости .NET 10](https://learn.microsoft.com/en-us/dotnet/core/install/windows).
- Для отдельной диагностики нужны Node.js 22, Codex CLI и существующий вход ChatGPT.

## Сборка, тесты и запуск

Команды выполняются в PowerShell из корня репозитория.

```powershell
dotnet restore .\CodexMonitor.slnx
.\scripts\build.ps1 -Configuration Debug
.\scripts\build.ps1 -Configuration Release
.\scripts\test.ps1 -Configuration Release
.\scripts\publish.ps1 -Configuration Release
& .\artifacts\win-x64\Release\CodexMonitor.exe
```

Сценарии принимают `Debug` и `Release`. Публикация создаёт один автономный EXE для `win-x64` в папке `artifacts\win-x64\<Configuration>`. Его можно запустить двойным щелчком. При первом запуске .NET извлекает нативные библиотеки во временный каталог Windows. [Публикация .NET в один файл](https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview)

## Получение лимитов

При открытии окна приложение запрашивает лимиты через локальный Codex App Server. Для нового запроса нажмите **Обновить**. Нужен существующий вход ChatGPT в установленном Codex. При ошибке окно показывает её причину и сохраняет последний успешный снимок до завершения приложения. Такой снимок помечается как устаревший.

Приложение ищет `codex.exe` в установленном npm-пакете Codex, в `PATH` и среди локальных бинарников Codex Desktop. Для явного выбора задайте абсолютный путь в переменной среды перед запуском. Переменная действует в текущем сеансе PowerShell и наследуется приложением.

```powershell
$env:CODEX_MONITOR_CODEX_PATH = 'C:\path\to\codex.exe'
& .\artifacts\win-x64\Release\CodexMonitor.exe
```

Для возврата к автоматическому поиску удалите переменную из сеанса через `Remove-Item Env:CODEX_MONITOR_CODEX_PATH`. Утилита Stage 00 доступна для независимой сверки.

```powershell
node .\tools\codex-rate-limits.mjs --json
```

Протокол, ограничения и результаты проверок описаны в [отчёте Stage 00](docs/rate-limits-research.md). Границы C#-проектов описаны в [документации архитектуры](docs/architecture.md).
