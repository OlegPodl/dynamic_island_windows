# Собирает Dynamic Island в один exe в папке publish.
# Запуск: powershell -ExecutionPolicy Bypass -File .\publish.ps1
#   -SelfContained — включить .NET внутрь exe (работает без установленного .NET 8, но весит ~170 МБ в exe, в zip около 70)
#   -Register      — сразу привязать пакет (доступ к уведомлениям) к папке publish

param(
    [switch]$SelfContained,
    [switch]$Register
)

$ErrorActionPreference = 'Stop'
$out = Join-Path $PSScriptRoot 'publish'

if (Get-Process DynamicIsland -ErrorAction SilentlyContinue) {
    Write-Warning 'Закройте Dynamic Island (иконка в трее → Выход) и запустите скрипт ещё раз.'
    exit 1
}

$sc = if ($SelfContained) { 'true' } else { 'false' }
dotnet publish (Join-Path $PSScriptRoot 'DynamicIsland.csproj') -c Release -r win-x64 --self-contained $sc `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=false `
    -p:DebugType=None `
    -o $out
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

# Лёгкий клиент хуков рядом с пилюлей. В однофайловой сборке BuildHookClient из csproj не работает,
# а без Hook.exe install-claude-hooks прописал бы «DynamicIsland.exe claude-hook» — 24 МБ на каждый вызов
# инструмента Claude. ClaudeHooksInstaller берёт DynamicIsland.Hook.exe, если он лежит рядом с exe.
dotnet publish (Join-Path $PSScriptRoot 'Hook\DynamicIsland.Hook.csproj') -c Release -r win-x64 --self-contained $sc `
    -p:PublishSingleFile=true `
    -p:EnableCompressionInSingleFile=false `
    -p:PublishTrimmed=$sc `
    -p:DebugType=None `
    -o $out
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

# Помощник перехвата Win/Alt+Tab (TV-148, NativeAOT) рядом с пилюлей: из него настройки ставят помощника в Program Files (с UAC).
# Нужны VS Build Tools (C++); нет их — публикация пилюли не ломается, просто без помощника.
$vsInstaller = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
if (Test-Path $vsInstaller) { $env:PATH += ";$vsInstaller" }
dotnet publish (Join-Path $PSScriptRoot 'KeyHelper\DynamicIsland.KeyHelper.csproj') -c Release -o $out
if ($LASTEXITCODE -ne 0) { Write-Warning 'Помощник перехвата не собрался: пилюля соберётся без него (перехват своим хуком, без админ-окон).' }

$exe = Join-Path $out 'DynamicIsland.exe'
Write-Host ("Готово: {0} ({1:N1} МБ)" -f $exe, ((Get-Item $exe).Length / 1MB))
$hookExe = Join-Path $out 'DynamicIsland.Hook.exe'
Write-Host ("Хуки:   {0} ({1:N1} МБ)" -f $hookExe, ((Get-Item $hookExe).Length / 1MB))

if ($Register) {
    & (Join-Path $PSScriptRoot 'register-package.ps1') -ExeDir $out
    Write-Host 'Чтобы хуки Claude Code и автозапуск смотрели на новый exe, выполните:'
    Write-Host "  & '$exe' install-claude-hooks"
    Write-Host '  и заново включите автозапуск в настройках пилюли.'
}
