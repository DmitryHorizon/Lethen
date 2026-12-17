# Сборка Lethen

Требования: Windows 11 x64 и .NET SDK 10.0.403 (или совместимый patch из global.json). Зависимости NuGet восстанавливаются из публичного источника; API-ключи и аккаунты для сборки не нужны.

Из корня распакованного архива исходников:

```powershell
dotnet restore Lethen.slnx
dotnet build Lethen.slnx -c Release --no-restore
dotnet publish src/Lethen.App/Lethen.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false -p:RuntimeFrameworkVersion=10.0.16 -o artifacts/portable
```

Проверка комплекта без чтения рабочего буфера, истории и настроек:

```powershell
artifacts/portable/Lethen.exe --verify-package
```

Код возврата 0 означает успешную проверку ресурсов и загрузки окон. Это не заменяет ручное тестирование. Голосовые модели и OCR-runtime не включены в архив исходников: они устанавливаются через настройки приложения. Для проверки отдельных компонентов смотрите проекты tests; это исполняемые проверки, а не набор dotnet test.

При обычном запуске программа записывает историю в свою папку. Для экспериментов используйте отдельную распакованную копию, сохраняя рабочие Data, Modules и settings.json.
