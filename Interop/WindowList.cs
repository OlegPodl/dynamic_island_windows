using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using DynamicIsland.Core;

namespace DynamicIsland.Interop;

/// <summary>Окна верхнего уровня для переключателя (EnumWindows идёт сверху вниз по Z-порядку — это и есть порядок Alt+Tab) и безопасные действия над ними.</summary>
internal static class WindowList
{
    private const int GwlExStyle = -20, GwOwner = 4, DwmwaCloaked = 14, SwRestore = 9;
    private const uint WmClose = 0x0010, ProcessQueryLimited = 0x1000, TokenQuery = 0x0008;

    private delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr h, int cmd);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr h, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr h, int cmd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] private static extern bool PostMessageW(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageNameW(IntPtr p, uint flags, StringBuilder sb, ref int size);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr p, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetTokenInformation(IntPtr token, int cls, out int info, int len, out int ret);

    /// <summary>Окна, подходящие для Alt+Tab-подобного списка, сверху вниз. Не больше <see cref="WindowSwitch.MaxWindows"/>.</summary>
    public static List<SwitchWindow> Snapshot()
    {
        var list = new List<SwitchWindow>();
        uint self = (uint)Environment.ProcessId;
        EnumWindows((h, _) =>
        {
            try
            {
                var facts = Facts(h);
                if (WindowSwitch.IsSwitchable(facts, self))
                {
                    var (path, elevated) = ProcessInfo(facts.Pid);
                    var exe = path != null ? WindowSwitch.CleanTitle(Path.GetFileNameWithoutExtension(path)) : "";
                    list.Add(new SwitchWindow(h.ToInt64(), facts.Pid, WindowSwitch.CleanTitle(facts.Title), exe, path, IsIconic(h), elevated));
                }
            }
            catch { }
            return list.Count < WindowSwitch.MaxWindows;
        }, IntPtr.Zero);
        return list;
    }

    private static WindowFacts Facts(IntPtr h)
    {
        var title = new StringBuilder(256); GetWindowTextW(h, title, title.Capacity);
        var cls = new StringBuilder(128); GetClassNameW(h, cls, cls.Capacity);
        GetWindowThreadProcessId(h, out var pid);
        int cloaked = 0;
        try { DwmGetWindowAttribute(h, DwmwaCloaked, out cloaked, sizeof(int)); } catch { }
        return new WindowFacts(IsWindowVisible(h), cloaked != 0, GetWindowLongPtr(h, GwlExStyle).ToInt64(),
            GetWindow(h, GwOwner) != IntPtr.Zero, title.ToString(), cls.ToString(), pid);
    }

    private static (string? path, bool elevated) ProcessInfo(uint pid)
    {
        var p = OpenProcess(ProcessQueryLimited, false, pid);
        if (p == IntPtr.Zero) return (null, true); // нет доступа к процессу — как правило это процесс с правами выше наших
        try
        {
            var sb = new StringBuilder(1024); int size = sb.Capacity;
            string? path = QueryFullProcessImageNameW(p, 0, sb, ref size) ? sb.ToString() : null;
            bool elevated = false;
            if (OpenProcessToken(p, TokenQuery, out var token))
            {
                try { elevated = GetTokenInformation(token, 20 /* TokenElevation */, out int e, sizeof(int), out _) && e != 0; }
                finally { CloseHandle(token); }
            }
            return (path, elevated);
        }
        finally { CloseHandle(p); }
    }

    /// <summary>Окно всё ещё то же: HWND жив, принадлежит тому же процессу и по-прежнему подходит для списка.</summary>
    public static bool Verify(SwitchWindow w)
    {
        var h = new IntPtr(w.Handle);
        if (!IsWindow(h)) return false;
        GetWindowThreadProcessId(h, out var pid);
        return pid == w.Pid && WindowSwitch.IsSwitchable(Facts(h), (uint)Environment.ProcessId);
    }

    /// <summary>Выводит окно вперёд. Разворачивание асинхронное: зависшее окно не вешает пилюлю.</summary>
    public static bool Activate(SwitchWindow w)
    {
        if (!Verify(w)) return false;
        var h = new IntPtr(w.Handle);
        if (IsIconic(h)) ShowWindowAsync(h, SwRestore);
        // Смена переднего окна применяется асинхронно: сразу после удачного SetForegroundWindow GetForegroundWindow может ещё показывать старое окно.
        // Живой замер (TV-148): из-за этого лишний «толчок» уходил уже в НОВОЕ окно и первый символ после Alt+Tab пропадал — поэтому сначала ждём применения.
        if (SetForegroundWindow(h) && WaitForeground(h)) return true;
        // Вывод окна вперёд разрешён только процессу, получившему последний ввод. Когда клавиши ловит помощник (TV-148), право идёт ему,
        // и без «толчка» окно не выходит вперёд — его кнопка на панели лишь мигает. Сначала толчок неназначенной клавишей (0xE8), затем,
        // если не хватило, Alt, но ТОЛЬКО под «маской»: одиночный Alt включает меню окна, и первый напечатанный символ пропадает.
        Tap(KeyMask);
        if (SetForegroundWindow(h) && WaitForeground(h)) { Log.Write("switch: foreground after nudge"); return true; }
        keybd_event(KeyAlt, 0, 0, UIntPtr.Zero);
        Tap(KeyMask);
        keybd_event(KeyAlt, 0, KeyUp, UIntPtr.Zero);
        var ok = SetForegroundWindow(h) && WaitForeground(h);
        Log.Write(ok ? "switch: foreground after masked Alt" : "switch: foreground denied");
        return ok;
    }

    /// <summary>Ждёт, пока окно станет передним (до ~80 мс): смена применяется не мгновенно.</summary>
    private static bool WaitForeground(IntPtr h)
    {
        for (int i = 0; i < 8; i++)
        {
            if (GetForegroundWindow() == h) return true;
            System.Threading.Thread.Sleep(10);
        }
        return GetForegroundWindow() == h;
    }

    private static void Tap(byte vk)
    {
        keybd_event(vk, 0, 0, UIntPtr.Zero);
        keybd_event(vk, 0, KeyUp, UIntPtr.Zero);
    }

    private const uint KeyUp = 0x0002;
    private const byte KeyAlt = 0x12;
    // 0xE8 — не назначенная клавиша (та же «маска», что гасит Пуск): меню окна не подсвечивается
    private static readonly byte KeyMask = (byte)KeyIntercept.VkMask;

    /// <summary>Просит окно закрыться (WM_CLOSE, как крестик): программа сама решит, спросить ли про несохранённое.</summary>
    public static bool Close(SwitchWindow w)
    {
        if (!Verify(w)) return false;
        return PostMessageW(new IntPtr(w.Handle), WmClose, IntPtr.Zero, IntPtr.Zero);
    }
}
