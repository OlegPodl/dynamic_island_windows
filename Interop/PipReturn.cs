using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using DynamicIsland.Core;

namespace DynamicIsland.Interop;

/// <summary>
/// «Вернуться на вкладку» для PiP (TV-34). Замер на живом Chrome: кнопка PiP OverlayWindowBackToTabButton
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
            GetCursorPos(out var cur);
            // Firefox отдаёт кнопку и без наведения, окно за экраном можно не трогать
            var btn = FindButton(pip);
            // Chrome: без наведения кнопки в дереве нет — спрятанное окно подводим под курсор
            if (btn == null && PipWindow.IsParked(r.left, r.top))
                SetWindowPos(pip, IntPtr.Zero, cur.x - (r.right - r.left) / 2, cur.y - (r.bottom - r.top) / 2, 0, 0, 0x0001 | 0x0004 | 0x0010);
            for (int i = 0; i < 15 && btn == null; i++)
            {
                SetCursorPos(cur.x + (i % 2 == 0 ? 1 : 0), cur.y); // шевельнуть мышь, чтобы PiP показал органы управления
                Thread.Sleep(100);
                btn = FindButton(pip);
            }
            SetCursorPos(cur.x, cur.y);
            if (btn != null && btn.TryGetCurrentPattern(InvokePattern.Pattern, out var p))
            {
                ((InvokePattern)p).Invoke();
                return true;
            }
        }
        catch { /* UIA недоступна или окно закрылось — идём запасным путём */ }
        return ActivateBrowser(pip);
    }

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
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int x, y; }
    private delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
}
