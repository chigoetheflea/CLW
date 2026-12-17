# Codex Monitor

Codex Monitor — настольное приложение Windows для мониторинга лимитов использования Codex. В Stage 01 приложение открывает техническое окно с названием. Проверенная на Stage 00 консольная диагностика доступна отдельно.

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

## Диагностика лимитов

```powershell
node .\tools\codex-rate-limits.mjs --json
```

Протокол, ограничения и результаты проверок описаны в [отчёте Stage 00](docs/rate-limits-research.md). Границы C#-проектов описаны в [документации архитектуры](docs/architecture.md).
