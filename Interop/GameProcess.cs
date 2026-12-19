using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DynamicIsland.Interop;

/// <summary>
/// Жив ли процесс игры сессии. Хэндл открывается один раз на сессию (OpenProcess) и закрывается в её конце:
/// проверка — один вызов GetExitCodeProcess, без перечисления процессов; повторное использование pid после выхода игры
/// не путает (хэндл держит именно тот процесс). Вызывается только из UI-потока.
/// </summary>
internal static class GameProcess
{
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const int STILL_ACTIVE = 259;

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetExitCodeProcess(SafeProcessHandle h, out int code);

    private static SafeProcessHandle? _handle;
    private static int _pid;

    /// <summary>Начало сессии: держим хэндл процесса. Не открылся (нет прав) — потом считаем процесс живым.</summary>
    public static void Open(int pid)
    {
        Close();
        try
        {
            var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return;
            _handle = new SafeProcessHandle(h, true);
            _pid = pid;
        }
        catch { Close(); }
    }

    /// <summary>Конец сессии (любой): хэндл закрывается.</summary>
    public static void Close()
    {
        var h = _handle;
        _handle = null; _pid = 0;
        try { h?.Dispose(); } catch { }
    }

    internal static bool HasHandle => _handle != null;
    internal static SafeProcessHandle? Current => _handle;

    /// <summary>Жив ли процесс pid. Нет хэндла (чужая сессия, нет прав) или ошибка — жив: лучше не закрыть сессию лишний раз.</summary>
    public static bool IsAlive(int pid)
    {
        try
        {
            var h = _handle;
            if (h == null || pid != _pid) return true;
            return !GetExitCodeProcess(h, out int code) || code == STILL_ACTIVE;
        }
        catch { return true; }
    }
}
