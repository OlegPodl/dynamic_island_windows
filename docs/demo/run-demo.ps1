# TV-179: демо-стенд для скриншотов README. Личного на экране быть не должно: выдуманный трек, выдуманные уведомления и экранное время.
# Запуск:  powershell -ExecutionPolicy Bypass -File docs\demo\run-demo.ps1 -Exe <путь к DynamicIsland.exe> -DemoPlayer <путь к DemoPlayer.exe> [-Id demo179]
# Закрыть: Stop-Process по PID, который скрипт напечатает (пилюля владельца не трогается — у стенда своя папка и свой мьютекс).
param(
    [Parameter(Mandatory)] [string] $Exe,
    [Parameter(Mandatory)] [string] $DemoPlayer,
    [string] $Id = 'demo179',
    [switch] $Backdrop   # однотонный фон вместо обоев (по умолчанию выключен: кадр — рабочий стол как есть)
)
$ErrorActionPreference = 'Stop'
$env:DYNAMICISLAND_BENCH = '1'; $env:DYNAMICISLAND_BENCH_ID = $Id; $env:DYNAMICISLAND_DEMO = '1'
$dir = Join-Path $env:TEMP "DynamicIsland.Bench.$Id"
New-Item -ItemType Directory -Force $dir | Out-Null

# Настройки: чужие системные уведомления Windows выключены, остальное по умолчанию.
'{"ShowSystemNotifications":false,"ScreenTimeEnabled":true}' | Set-Content -Encoding utf8 (Join-Path $dir 'settings.json')

# Экранное время: выдуманные приложения за последние 7 дней.
$apps = @{ chrome = 5400; Code = 4200; explorer = 1500; Figma = 2100; Slack = 1200; Notion = 900; Terminal = 1800 }
$log = @{}
0..6 | ForEach-Object {
    $k = (Get-Date).AddDays(-$_).ToString('yyyy-MM-dd'); $f = if ($_ -eq 0) { 1.0 } else { 0.8 + 0.05 * $_ }
    $day = @{}; foreach ($n in $apps.Keys) { $day[$n] = [long]($apps[$n] * $f) }
    $log[$k] = @{ Apps = $day; Games = @{ 'Demo Game' = [long](2700 * $f) } }
}
($log | ConvertTo-Json -Depth 5 -Compress) | Set-Content -Encoding utf8 (Join-Path $dir 'screentime.json')

# Буфер обмена: выдуманный текст (история копирований показывается в хабе).
$p = Start-Process $DemoPlayer -WindowStyle Hidden -PassThru
Write-Host "DemoPlayer PID $($p.Id)"
$bd = $null
if ($Backdrop) { $bd = Start-Process powershell -ArgumentList '-ExecutionPolicy','Bypass','-File',(Join-Path $PSScriptRoot 'backdrop.ps1') -PassThru; Start-Sleep 2 }
$pill = Start-Process $Exe -PassThru
Write-Host "Стенд PID $($pill.Id) (BENCH_ID=$Id); закрыть: Stop-Process -Id $($pill.Id),$($p.Id)$(if ($bd) { ',' + $bd.Id }) (фон — ещё и Esc)"
Start-Sleep 6
foreach ($t in 'Lorem ipsum dolor sit amet', 'https://example.com/demo', 'Встреча в 15:00, переговорная 2') {
    Set-Clipboard -Value $t; Start-Sleep -Milliseconds 700
}
# Уведомления: выдуманные, через локальный API пилюли (подпись «Скрипт · …» ставит сама пилюля).
$hook = Join-Path (Split-Path $Exe) 'DynamicIsland.Hook.exe'
if (Test-Path $hook) {
    & $hook notify 'Сборка готова' 'Все 128 тестов прошли' 'CI'
    Start-Sleep 7
    & $hook notify 'Напоминание' 'Созвон с командой через 10 минут' 'Календарь'
}
