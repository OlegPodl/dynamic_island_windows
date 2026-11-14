using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using DynamicIsland.Core;
using DynamicIsland.Interop;

namespace DynamicIsland.Services;

/// <summary>Открывает окно, в котором работает Claude: терминал или VS Code с сессией Claude Code, иначе приложение Claude.</summary>
internal static class ClaudeWindowOpener
{
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);

    private const uint GA_ROOTOWNER = 3;
    private const uint GW_OWNER = 4;

    public static void Open(long consoleHwnd, int[] pids)
    {
        try
        {
            var hwnd = FromConsole(new IntPtr(consoleHwnd));
            if (hwnd != IntPtr.Zero)
            {
                Log.Write("claude open: console window");
                Native.ActivateWindow(hwnd);
                return;
            }

            hwnd = FromAncestors(pids);
            if (hwnd != IntPtr.Zero)
            {
                Log.Write("claude open: ancestor window");
                Native.ActivateWindow(hwnd);
                return;
            }

            OpenDesktopApp();
        }
        catch (Exception ex)
        {
            Log.Write($"claude open failed: {ex.Message}");
        }
    }

    /// <summary>Обычная консоль видна сама; у Windows Terminal окно консоли скрытое, а видимый — его владелец.</summary>
    private static IntPtr FromConsole(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return IntPtr.Zero;
        if (Native.IsVisible(hwnd)) return hwnd;
        foreach (var candidate in new[] { GetAncestor(hwnd, GA_ROOTOWNER), GetWindow(hwnd, GW_OWNER) })
            if (candidate != IntPtr.Zero && candidate != hwnd && Native.IsVisible(candidate))
                return candidate;
        return IntPtr.Zero;
    }

    /// <summary>Ближайший родительский процесс с видимым окном: оболочка → терминал / VS Code.</summary>
    private static IntPtr FromAncestors(int[] pids)
    {
        foreach (var pid in pids)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                // Дальше пошли бы проводник и системные процессы
                if (p.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase)) break;
                var h = p.MainWindowHandle;
                if (h != IntPtr.Zero && Native.IsVisible(h)) return h;
            }
            catch
            {
                // процесс уже завершился
            }
        }
        return IntPtr.Zero;
    }

    /// <summary>Приложение Claude: открытое окно или запуск по ярлыку из меню «Пуск».</summary>
    public static void OpenDesktopApp()
    {
        foreach (var p in Process.GetProcessesByName("claude"))
        {
            using (p)
            {
                // claude.exe без окна — это сам Claude Code, его пропускаем
                if (p.MainWindowHandle != IntPtr.Zero && Native.IsVisible(p.MainWindowHandle))
                {
                    Log.Write("claude open: desktop app window");
                    Native.ActivateWindow(p.MainWindowHandle);
                    return;
                }
            }
        }

        var shortcut = FindShortcut();
        if (shortcut != null)
        {
            // Повторный запуск показывает уже открытое (свёрнутое в трей) окно
            Log.Write($"claude open: {shortcut}");
            Process.Start(new ProcessStartInfo(shortcut) { UseShellExecute = true });
            return;
        }
        Log.Write("claude open: nothing found");
    }

    private static string? FindShortcut()
    {
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
        };
        foreach (var root in roots.Where(Directory.Exists))
        {
            try
            {
                var lnk = Directory.EnumerateFiles(root, "Claude.lnk", SearchOption.AllDirectories).FirstOrDefault();
                if (lnk != null) return lnk;
            }
            catch
            {
                // нет доступа к какой-то подпапке
            }
        }
        return null;
    }
}
