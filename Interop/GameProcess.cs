using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DynamicIsland.Interop;

/// <summary>
/// Жив ли процесс игры сессии. Хэндл открывается один раз на сессию (OpenProcess) и закрывается в её конце:
/// проверка — WaitForSingleObject(h, 0), без перечисления процессов; повторное использование pid после выхода игры
/// не путает (хэндл держит именно тот процесс). Вызывается только из UI-потока.
/// Игры с античитом могут не отдать хэндл: тогда на каждом тике одна дешёвая проверка «есть ли такой pid» (по коду ошибки OpenProcess),
/// а пауза без возврата дольше <see cref="BlindPauseLimit"/> закрывает сессию — pid мог достаться другому процессу.
/// </summary>
internal static class GameProcess
{
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000, SYNCHRONIZE = 0x00100000;
    private const uint WAIT_TIMEOUT = 258;
    private const int ERROR_INVALID_PARAMETER = 87; // процесса с таким pid нет

    /// <summary>Сколько игра без хэндла может быть не в фокусе, пока сессия ещё считается идущей.</summary>
    public static readonly TimeSpan BlindPauseLimit = TimeSpan.FromMinutes(30);

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(IntPtr h, out int code);
    private const int STILL_ACTIVE = 259;
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(SafeProcessHandle h, uint ms);

    private static SafeProcessHandle? _handle;
    private static int _pid;

    /// <summary>Начало сессии: держим хэндл процесса. Не открылся (нет прав, античит) — работает запасная проверка.</summary>
    public static void Open(int pid)
    {
        Close();
        try
        {
            var h = OpenProcess(SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) h = OpenProcess(SYNCHRONIZE, false, pid); // хотя бы ожидание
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

    /// <summary>
    /// Жив ли процесс pid; pausedFor — сколько игра уже не в фокусе. Есть хэндл — точный ответ.
    /// Нет хэндла — «есть ли такой pid» и предел паузы. Неизвестная ошибка — жив: лучше не закрыть сессию лишний раз.
    /// </summary>
    public static bool IsAlive(int pid, TimeSpan pausedFor)
    {
        try
        {
            var h = _handle;
            if (h != null && pid == _pid) return WaitForSingleObject(h, 0) == WAIT_TIMEOUT;
            if (h != null) return true; // чужой pid хэндлом не проверяем
            return IsAliveBlind(pid, pausedFor);
        }
        catch { return true; }
    }

    /// <summary>Запасная проверка без хэндла: pid существует (даже если права не дали открыть) и пауза не дольше предела.</summary>
    internal static bool IsAliveBlind(int pid, TimeSpan pausedFor)
    {
        if (pausedFor > BlindPauseLimit) return false;
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h != IntPtr.Zero)
        {
            // процесс уже вышел, но кто-то ещё держит его хэндл — pid «существует», хотя игры нет; код выхода это различает
            bool running = !GetExitCodeProcess(h, out int code) || code == STILL_ACTIVE;
            CloseHandle(h);
            return running;
        }
        return Marshal.GetLastWin32Error() != ERROR_INVALID_PARAMETER;
    }
}
