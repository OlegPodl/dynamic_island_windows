<#
  TV-149: программные нажатия для проверки Win и Alt+Tab на СТЕНДЕ (Debug-сборка пилюли, DYNAMICISLAND_BENCH=1, DYNAMICISLAND_BENCH_INJECT=1).
  Нажатия идут с меткой qa (dwExtraInfo = 0x3148434E45424151); пилюля стенда считает их настоящими. Обычная пилюля и помощник их игнорируют.
  Примеры:   .\send-qa-keys.ps1 -Keys WinTap
             .\send-qa-keys.ps1 -Keys AltTab -Tabs 2
  Все клавиши отпускаются в конце (finally); после прогона проверь GetAsyncKeyState.
  ВАЖНО: работает только на пути «свой хук пилюли». Помощник (Program Files) программный ввод игнорирует, поэтому стенд запускай с
  DYNAMICISLAND_KEYHELPER_PATH=C:\nonexistent\DynamicIsland.KeyHelper.exe — тогда он не подключится к установленному помощнику.
  Полный набор переменных стенда: DYNAMICISLAND_BENCH=1, DYNAMICISLAND_BENCH_ID=<id>, DYNAMICISLAND_BENCH_INJECT=1, DYNAMICISLAND_KEYHELPER_PATH=…;
  пилюля — Debug-сборка. Признак успеха: после Win/Alt+Tab-нажатия в журнале стенда нет ошибок, а наш Start/переключатель открылся
  (Win без нашей метки или без флага — открывается обычный Пуск Windows).
#>
param(
    [ValidateSet('WinTap', 'AltTab', 'Type', 'AltTabType')][string]$Keys = 'WinTap',
    [string]$Text = 'abc',          # для Type и AltTabType: A-Z, 0-9, пробел; уходят КОДЫ клавиш, символ зависит от раскладки (в русской «abc» → «фис»)
    [int]$TypeDelayMs = 30,         # для AltTabType: пауза между Alt-up и первой буквой (как быстро печатает человек после Alt+Tab)
    [int]$Tabs = 1,
    [int]$HoldMs = 120
)
# SendInput собираем в C#: в PowerShell структура — значение, и «$i.u.ki.wVk = …» меняет копию (клавиша уходит с кодом 0)
Add-Type -Namespace Qa -Name Kb -MemberDefinition @'
[StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public UIntPtr dwExtraInfo; }
[StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public UIntPtr dwExtraInfo; }
[StructLayout(LayoutKind.Explicit)] public struct U { [FieldOffset(0)] public KEYBDINPUT ki; [FieldOffset(0)] public MOUSEINPUT mi; }
[StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint type; public U u; }
[DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint n, INPUT[] i, int size);
public static uint Key(ushort vk, bool up, ulong marker)
{
    var i = new INPUT { type = 1 };
    i.u.ki.wVk = vk;
    i.u.ki.dwFlags = up ? 2u : 0u;
    i.u.ki.dwExtraInfo = new UIntPtr(marker);
    return SendInput(1, new[] { i }, Marshal.SizeOf(typeof(INPUT)));
}
'@
$marker = [uint64]0x3148434E45424151
function Send-Key([int]$vk, [bool]$up) {
    if ([Qa.Kb]::Key([uint16]$vk, $up, $marker) -ne 1) { throw "SendInput не отправил клавишу $vk" }
}
# набор текста: буквы/цифры/пробел с меткой qa (отпускаются сразу; если ошибка между down и up — finally ниже отпустит)
function Type-Text([string]$t) {
    if ($t -notmatch '^[A-Za-z0-9 ]+$') { throw "Type: допустимы только A-Z, 0-9 и пробел (проверяется до отправки первой клавиши)" }
    foreach ($ch in $t.ToUpperInvariant().ToCharArray()) {
        if ($ch -notmatch '^[A-Z0-9 ]$') { throw "Type: допустимы только A-Z, 0-9 и пробел, получено '$ch'" }
        $vk = [int][char]$ch
        Send-Key $vk $false; $script:down += $vk; Start-Sleep -Milliseconds 15; Send-Key $vk $true
        $script:down = @($script:down | Where-Object { $_ -ne $vk }); Start-Sleep -Milliseconds 25
    }
}
$down = @()
try {
    switch ($Keys) {
        'WinTap' { Send-Key 0x5B $false; $down += 0x5B; Start-Sleep -Milliseconds $HoldMs; Send-Key 0x5B $true; $down = @() }
        { $_ -in 'AltTab', 'AltTabType' } {
            Send-Key 0xA4 $false; $down += 0xA4; Start-Sleep -Milliseconds $HoldMs
            for ($n = 0; $n -lt $Tabs; $n++) { Send-Key 0x09 $false; $down += 0x09; Start-Sleep -Milliseconds 40; Send-Key 0x09 $true; $down = @($down | Where-Object { $_ -ne 0x09 }); Start-Sleep -Milliseconds $HoldMs }
            Send-Key 0xA4 $true; $down = @()
            if ($Keys -eq 'AltTabType') { Start-Sleep -Milliseconds $TypeDelayMs; Type-Text $Text }
        }
        'Type' { Type-Text $Text }
    }
}
finally { foreach ($vk in $down) { Send-Key $vk $true } }
