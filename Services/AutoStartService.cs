using System;
using DynamicIsland.Core;
using Microsoft.Win32;

namespace DynamicIsland.Services;

/// <summary>Автозапуск через HKCU\...\Run. После упаковки в MSIX (шаг 3) заменим на StartupTask.</summary>
internal static class AutoStartService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "DynamicIsland";

    public static void Sync(bool enabled)
    {
        // Стендовая копия не должна переписывать автозапуск пользователя на свой exe
        if (BenchMode.IsOn)
        {
            Log.Write("autostart: bench mode, registry untouched");
            return;
        }
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true)
                            ?? Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled)
            {
                var exe = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exe))
                    key.SetValue(ValueName, $"\"{exe}\"");
            }
            else if (key.GetValue(ValueName) != null)
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // нет доступа к реестру — тихо пропускаем
        }
    }
}
