using System;

namespace DynamicIsland.Core;

/// <summary>Окно в списке переключателя. Handle — HWND как число; Pid запоминаем, чтобы при активации убедиться, что за этим HWND не появилось чужое окно.</summary>
public sealed record SwitchWindow(long Handle, uint Pid, string Title, string ExeName, string? ExePath, bool Minimized, bool Elevated);

/// <summary>Что системные функции сказали об окне (отдельно от вызовов, чтобы правила проверялись тестами).</summary>
public sealed record WindowFacts(bool Visible, bool Cloaked, long ExStyle, bool HasOwner, string Title, string ClassName, uint Pid);

/// <summary>Чистые правила переключателя окон: какие окна показывать (как Alt+Tab) и как двигается выбор.</summary>
public static class WindowSwitch
{
    public const long WsExToolWindow = 0x80, WsExAppWindow = 0x40000, WsExNoActivate = 0x08000000;
    public const int MaxWindows = 60, MaxTitle = 200;

    private static readonly string[] ShellClasses = { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland" };

    /// <summary>Окно, которое показал бы Alt+Tab: видимое, не скрытое («cloaked» — окна других рабочих столов и спящие приложения Store),
    /// не служебное (tool-window без AppWindow), без владельца (иначе это диалог своего окна), с названием, не оболочка и не мы сами.</summary>
    public static bool IsSwitchable(WindowFacts f, uint selfPid)
    {
        if (!f.Visible || f.Cloaked || f.Pid == 0 || f.Pid == selfPid) return false;
        if (string.IsNullOrWhiteSpace(f.Title)) return false;
        if (Array.IndexOf(ShellClasses, f.ClassName) >= 0) return false;
        bool app = (f.ExStyle & WsExAppWindow) != 0;
        if ((f.ExStyle & WsExToolWindow) != 0 && !app) return false;
        if ((f.ExStyle & WsExNoActivate) != 0 && !app) return false;
        if (f.HasOwner && !app) return false;
        return true;
    }

    /// <summary>С какого окна начинается выбор: как в Alt+Tab — сразу следующее после текущего (индекс 1); окно одно — оно.</summary>
    public static int InitialIndex(int count) => count > 1 ? 1 : 0;

    /// <summary>Шаг по списку по кругу; назад или вперёд. Пустой список — -1.</summary>
    public static int Move(int current, int count, bool backwards)
    {
        if (count <= 0) return -1;
        int c = Math.Clamp(current, 0, count - 1);
        return backwards ? (c - 1 + count) % count : (c + 1) % count;
    }

    /// <summary>Название окна и имя программы — чужие строки: без управляющих и невидимых знаков, ограниченной длины.</summary>
    public static string CleanTitle(string? s) => SafeText.Clean(s, MaxTitle);
}
