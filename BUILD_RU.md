# Как пересобрать VisorCam 0.3.7 на Windows

Нужны .NET 8 SDK, установленная Lethal Company и BepInExPack 5.4.2305 в одном профиле. Игровые DLL и BepInEx не входят в этот ZIP, скрипт использует локальные копии и не меняет игру.

1. Распакуй исходники в отдельную папку.
2. Открой PowerShell в распакованной папке и выполни:
   ```powershell
   .\Build-Release.ps1
   ```
3. Если скрипт не нашёл пути, задай свои:
   ```powershell
   .\Build-Release.ps1 -GameDir 'C:\steam\steamapps\common\Lethal Company' -BepInExCore "$env:APPDATA\r2modmanPlus-local\LethalCompany\profiles\MyProfile\BepInEx\core"
   ```
   Папка игры содержит `Lethal Company.exe`; папка `BepInEx\core` содержит `BepInEx.dll`. Профиль можно открыть через **Settings → Browse profile folder**. Если запуск скриптов заблокирован политикой, открой скрипт как текст, проверь его и используй разовый запуск `powershell -NoProfile -ExecutionPolicy Bypass -File .\Build-Release.ps1`. Постоянные настройки PowerShell не меняются.
4. Результат для игроков: `dist\Ludograd-VisorCam-0.3.7.zip`. DLL отдельно: `bin\Release\netstandard2.1\Ludograd.VisorCam.dll`. Скрипт сначала гоняет тесты и не устанавливает мод за тебя.

**Перед публикацией:** на отдельном профиле проверь в игре F9 → F10 → осмотр по бокам → F9, затем F8/F7 в закрытом лобби с другом. Для проверки Alt+Tab не включай F7 вне закрытого лобби. Публичная публикация на Thunderstore отдельно; подготовленный ZIP не опубликован. В TikTok лучше давать ссылку на страницу мода после проверки, а не просить скачивать DLL из случайного зеркала.
