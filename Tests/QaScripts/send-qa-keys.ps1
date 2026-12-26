<#
  TV-149: программные нажатия для проверки Win и Alt+Tab на СТЕНДЕ (Debug-сборка пилюли, DYNAMICISLAND_BENCH=1, DYNAMICISLAND_BENCH_INJECT=1).
  Нажатия идут с меткой qa (dwExtraInfo = 0x3148434E45424151); пилюля стенда считает их настоящими. Обычная пилюля и помощник их игнорируют.
  Примеры:   .\send-qa-keys.ps1 -Keys WinTap
             .\send-qa-keys.ps1 -Keys AltTab -Tabs 2
  Все клавиши отпускаются в конце (finally); после прогона проверь GetAsyncKeyState.
#>
param(
    [ValidateSet('WinTap', 'AltTab')][string]$Keys = 'WinTap',
    [int]$Tabs = 1,
    [int]$HoldMs = 120
)
Add-Type -Namespace Qa -Name Kb -MemberDefinition @'
[StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public UIntPtr dwExtraInfo; }
[StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public UIntPtr dwExtraInfo; }
[StructLayout(LayoutKind.Explicit)] public struct U { [FieldOffset(0)] public KEYBDINPUT ki; [FieldOffset(0)] public MOUSEINPUT mi; }
[StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint type; public U u; }
[DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] i, int size);
'@
$marker = [UIntPtr]::new(0x3148434E45424151)
function Send-Key([ushort]$vk, [bool]$up) {
    $i = New-Object Qa.Kb+INPUT
    $i.type = 1
    $i.u.ki.wVk = $vk
    $i.u.ki.dwFlags = $(if ($up) { 2 } else { 0 })
    $i.u.ki.dwExtraInfo = $marker
    [void][Qa.Kb]::SendInput(1, @($i), [Runtime.InteropServices.Marshal]::SizeOf([Type][Qa.Kb+INPUT]))
}
$down = @()
try {
    switch ($Keys) {
        'WinTap' { Send-Key 0x5B $false; $down += 0x5B; Start-Sleep -Milliseconds $HoldMs; Send-Key 0x5B $true; $down = @() }
        'AltTab' {
            Send-Key 0xA4 $false; $down += 0xA4; Start-Sleep -Milliseconds $HoldMs
            for ($n = 0; $n -lt $Tabs; $n++) { Send-Key 0x09 $false; Start-Sleep -Milliseconds 40; Send-Key 0x09 $true; Start-Sleep -Milliseconds $HoldMs }
            Send-Key 0xA4 $true; $down = @()
        }
    }
}
finally { foreach ($vk in $down) { Send-Key $vk $true } }
