using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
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
        var gen = Interlocked.Increment(ref _activations);
        var fg0 = GetForegroundWindow();
        // На потоке UI — только один быстрый вызов; всё ожидание и «толчки» уходят в фоновую задачу (окно пилюли не замирает).
        bool ok = SetForegroundWindow(h);
        if (ok && GetForegroundWindow() == h) return true;
        _ = Settle(h, ok, gen, fg0);
        return true; // окно живо и подходит; выйдет ли оно вперёд, докажет фоновая задача (и запишет в журнал)
    }

    private static int _activations;

    /// <summary>
    /// Фоновое доведение: смена переднего окна применяется асинхронно, поэтому сначала ждём (мгновенная сверка давала ложный отказ, и лишний «толчок»
    /// 0xE8 уходил в уже НОВОЕ окно — Telegram терял первую букву, замер TV-148). Толчок — только при настоящем отказе. Общий бюджет — <see cref="BudgetMs"/>,
    /// ожидание — через Task.Delay (поток не держим). Если за это время запросили другое окно, прекращаем: чужую активацию не портим.
    /// </summary>
    private static async Task Settle(IntPtr h, bool firstOk, int gen, IntPtr fg0)
    {
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            if (firstOk && await WaitForeground(h, gen, sw, 50)) return;
            if (gen != Volatile.Read(ref _activations) || UserMoved(fg0, h)) return;
            // Вывод окна вперёд разрешён только процессу, получившему последний ввод. Когда клавиши ловит помощник (TV-148), право идёт ему,
            // и без «толчка» окно не выходит вперёд — его кнопка на панели лишь мигает. Сначала толчок неназначенной клавишей (0xE8), затем,
            // если не хватило, Alt, но ТОЛЬКО под «маской»: одиночный Alt включает меню окна, и первый напечатанный символ пропадает.
            Tap(KeyMask);
            if (SetForegroundWindow(h) && await WaitForeground(h, gen, sw, 80)) { Log.Write("switch: foreground after nudge"); return; }
            if (gen != Volatile.Read(ref _activations) || UserMoved(fg0, h)) return;
            keybd_event(KeyAlt, 0, 0, UIntPtr.Zero);
            Tap(KeyMask);
            keybd_event(KeyAlt, 0, KeyUp, UIntPtr.Zero);
            var ok = SetForegroundWindow(h) && await WaitForeground(h, gen, sw, BudgetMs);
            Log.Write(ok ? "switch: foreground after masked Alt" : "switch: foreground denied");
        }
        catch (Exception ex) { Log.Write($"switch: settle failed: {ex.GetType().Name}"); }
    }

    /// <summary>
    /// Пользователь сам сменил окно за время ожидания (кликнул/переключил): тогда передним стало не прежнее и не нужное нам окно — толчок мог бы
    /// совпасть с его вводом (Alt+буква — меню), поэтому не толкаем. Пустое переднее окно (миг смены) — не в счёт.
    /// </summary>
    private static bool UserMoved(IntPtr fg0, IntPtr h)
    {
        var f = GetForegroundWindow();
        return f != IntPtr.Zero && f != fg0 && f != h;
    }

    /// <summary>Общий бюджет ожидания переднего окна на одно переключение, мс.</summary>
    internal const int BudgetMs = 100;

    /// <summary>Ждёт, пока окно станет передним, до отметки <paramref name="untilMs"/> общего таймера; ждёт через Task.Delay, поток не занят.</summary>
    private static async Task<bool> WaitForeground(IntPtr h, int gen, System.Diagnostics.Stopwatch sw, int untilMs)
    {
        while (true)
        {
            if (GetForegroundWindow() == h) return true;
            if (gen != Volatile.Read(ref _activations) || sw.ElapsedMilliseconds >= untilMs) return GetForegroundWindow() == h;
            await Task.Delay(10);
        }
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
