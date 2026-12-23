using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using DynamicIsland.Core;

namespace DynamicIsland.Interop;

/// <summary>
/// «Вернуться на вкладку» для PiP. Замер на живом Chrome: кнопка PiP OverlayWindowBackToTabButton
/// появляется в UI Automation только пока над окном есть курсор; Invoke возвращает видео во вкладку и закрывает PiP.
/// Запасной путь — вывести на передний план главное окно браузера того же процесса.
/// Вызывать НЕ из UI-потока (ждёт до пары секунд). UIAutomationClient грузится только здесь, по клику.
/// </summary>
internal static class PipReturn
{
    public static bool ToTab(IntPtr pip)
    {
        try
        {
            if (!GetWindowRect(pip, out var r)) return false;
            // Firefox отдаёт кнопку и без наведения. Chrome показывает органы управления (и кнопку в UIA) по наведению:
            // шлём окну сообщения WM_MOUSEMOVE. Курсор пользователя НЕ трогаем (TV-118: SetCursorPos ездил по экрану),
            // окно с места не двигаем.
            var btn = FindButton(pip);
            for (int i = 0; i < 15 && btn == null; i++)
            {
                Hover(pip, r.right - r.left, r.bottom - r.top, i);
                Thread.Sleep(100);
                btn = FindButton(pip);
            }
            if (btn != null && btn.TryGetCurrentPattern(InvokePattern.Pattern, out var p))
            {
                ((InvokePattern)p).Invoke();
                return true;
            }
        }
        catch { /* UIA недоступна или окно закрылось — идём запасным путём */ }
        return ActivateBrowser(pip);
    }

    /// <summary>Имитация наведения мыши на PiP сообщением в очередь окна и его дочерних окон; реальная мышь не двигается.</summary>
    private static void Hover(IntPtr pip, int w, int h, int step)
    {
        IntPtr lp = PipWindow.HoverLParam(w, h, step);
        PostMessage(pip, WM_MOUSEMOVE, IntPtr.Zero, lp);
        EnumChildWindows(pip, (c, _) => { PostMessage(c, WM_MOUSEMOVE, IntPtr.Zero, lp); return true; }, IntPtr.Zero);
    }

    private const uint WM_MOUSEMOVE = 0x0200;

    private static AutomationElement? FindButton(IntPtr pip)
    {
        var root = AutomationElement.FromHandle(pip);
        foreach (AutomationElement e in root.FindAll(TreeScope.Descendants, Condition.TrueCondition))
            if (PipWindow.IsBackToTabButton(e.Current.ClassName, e.Current.AutomationId)) return e;
        return null;
    }

    /// <summary>Главное окно браузера того же процесса, что и PiP (не само PiP).</summary>
    private static bool ActivateBrowser(IntPtr pip)
    {
        GetWindowThreadProcessId(pip, out uint pid);
        var found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            if (h == pip || !IsWindowVisible(h)) return true;
            GetWindowThreadProcessId(h, out uint p);
            if (p != pid) return true;
            var cls = new StringBuilder(64);
            if (GetClassName(h, cls, cls.Capacity) == 0 || !PipWindow.IsBrowserClass(cls.ToString())) return true;
            var title = new StringBuilder(8);
            if (GetWindowText(h, title, title.Capacity) == 0) return true; // безымянные служебные окна
            found = h; return false;
        }, IntPtr.Zero);
        if (found == IntPtr.Zero) return false;
        Native.ActivateWindow(found);
        return true;
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int left, top, right, bottom; }
    private delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr h, EnumProc p, IntPtr l);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
}
