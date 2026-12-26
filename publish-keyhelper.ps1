# Собирает помощника перехвата Win/Alt+Tab (TV-148) в один маленький exe (NativeAOT) в папку keyhelper-publish.
# Нужны Visual Studio Build Tools (C++); vswhere.exe добавляем в PATH сами.
# Запуск: powershell -ExecutionPolicy Bypass -File .\publish-keyhelper.ps1
$ErrorActionPreference = 'Stop'
$vsInstaller = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
if (Test-Path $vsInstaller) { $env:PATH += ";$vsInstaller" }
$out = Join-Path $PSScriptRoot 'keyhelper-publish'
dotnet publish (Join-Path $PSScriptRoot 'KeyHelper\DynamicIsland.KeyHelper.csproj') -c Release -o $out
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
$exe = Join-Path $out 'DynamicIsland.KeyHelper.exe'
Write-Host ("Готово: {0} ({1:N2} МБ)" -f $exe, ((Get-Item $exe).Length / 1MB))
