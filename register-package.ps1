# Регистрирует Dynamic Island как "разреженный" пакет, чтобы приложению был доступен API чтения уведомлений.
# Нужен включённый режим разработчика (Параметры → Система → Для разработчиков).
# Запуск: powershell -ExecutionPolicy Bypass -File .\register-package.ps1
# Для опубликованной сборки: .\register-package.ps1 -ExeDir .\publish
# Из распакованного релиза (exe лежит рядом со скриптом) параметры не нужны.

param(
    # Рядом со скриптом лежит DynamicIsland.exe (распакованный релиз) — берём эту папку, иначе сборка из исходников
    [string]$ExeDir = $(if (Test-Path (Join-Path $PSScriptRoot 'DynamicIsland.exe')) { $PSScriptRoot } else { Join-Path $PSScriptRoot 'bin\Debug\net8.0-windows10.0.19041.0' })
)

$ErrorActionPreference = 'Stop'
$manifest = Join-Path $PSScriptRoot 'Package\AppxManifest.xml'

if (-not (Test-Path (Join-Path $ExeDir 'DynamicIsland.exe'))) {
    Write-Error "Не найден DynamicIsland.exe в '$ExeDir'. Сначала выполните dotnet build."
}

$unlock = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock' -ErrorAction SilentlyContinue
if (-not $unlock -or $unlock.AllowDevelopmentWithoutDevLicense -ne 1) {
    Write-Warning 'Включите режим разработчика (открываю параметры) и запустите скрипт ещё раз.'
    Start-Process 'ms-settings:developers'
    exit 1
}

if (Get-Process DynamicIsland -ErrorAction SilentlyContinue) {
    Write-Warning 'Закройте Dynamic Island (иконка в трее → Выход) и запустите скрипт ещё раз.'
    exit 1
}

$old = Get-AppxPackage -Name DynamicIsland
if ($old) {
    Write-Host 'Удаляю прошлую регистрацию...'
    $old | Remove-AppxPackage
}

$exeDirFull = (Resolve-Path $ExeDir).Path
Add-AppxPackage -Register $manifest -ExternalLocation $exeDirFull
Write-Host "Готово. Пакет связан с папкой: $exeDirFull"
Write-Host 'Запустите DynamicIsland.exe; при первом запуске Windows спросит доступ к уведомлениям.'
