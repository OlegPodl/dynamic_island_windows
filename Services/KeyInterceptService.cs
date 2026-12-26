using System;
using System.Runtime.InteropServices;
using System.Threading;
using DynamicIsland.Core;
using DynamicIsland.Interop;

namespace DynamicIsland.Services;

/// <summary>
/// Перехват одиночного Win и Alt+Tab (TV-144) на WH_KEYBOARD_LL. Хук стоит только пока включён выключатель, пилюля показана
/// и нет полноэкранного окна/игры: SetActive(true/false) зовёт App по событиям, таймеров нет. Хук живёт на своём лёгком потоке
/// с циклом сообщений (UI-поток занят — лаг всему вводу), поток уходит вместе с хуком.
/// В колбэке — только разбор кода и автомат (KeyIntercept) и, при необходимости, вставка 0xE8; показ окон идёт через post в UI-поток.
/// Коды клавиш никуда не пишутся и не логируются; в журнал уходят только фиксированные строки о сбоях.
/// </summary>
public sealed class KeyInterceptService : IDisposable
{
    public const string UipiNote = "Не работает, пока спереди окно с правами администратора — там действуют обычные Win и Alt+Tab.";
    public const string PrivacyNote = "Приложение смотрит только Win, Alt, Ctrl, Shift, Tab, Esc, Caps Lock и Num Lock: символы, которые вы печатаете, не читаются и нигде не записываются.";

    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100, WM_SYSKEYDOWN = 0x0104;
    private const uint LLKHF_INJECTED = 0x10, LLKHF_ALTDOWN = 0x20;
    private const uint WM_QUIT = 0x0012;
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003, WINEVENT_OUTOFCONTEXT = 0, WINEVENT_SKIPOWNPROCESS = 2;

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
    private delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public UIntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public UIntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Explicit)]
    private struct INPUT_UNION { [FieldOffset(0)] public KEYBDINPUT ki; [FieldOffset(0)] public MOUSEINPUT mi; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public UIntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public INPUT_UNION u; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public IntPtr hwnd; public uint message; public UIntPtr wParam; public IntPtr lParam; public uint time; public int x, y; }

    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr hMod, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint thread, uint msg, UIntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] private static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("kernel32.dll")] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();

    private readonly Action<Action> _post;
    private readonly Func<bool> _isFullscreen;
    private readonly object _gate = new();
    private KeyIntercept _auto = new();
    private Thread? _thread;
    private uint _threadId;
    private bool _disposed;
    private HookProc? _proc;
    private WinEventProc? _fgProc;
    private volatile bool _startFailed;
    private volatile int _lastRealPid; // последний передний процесс, не являющийся меню «Пуск» Windows: под ним права и проверяем
    private volatile bool _higherAtDown; // спереди окно с правами выше наших на первом Win/Alt (UIPI): не перехватываем
    private volatile bool _fsAtDown; // полноэкранное было на первом нажатии Win/Alt: решение держим до отпускания (F11 в браузере)
    private IntPtr _kb; // хук клавиатуры: ставится и снимается только на потоке хука

    /// <summary>Запрос действия (приходит через post, то есть на UI-потоке).</summary>
    public event Action<InterceptAction>? Requested;

    /// <summary>Клавиатурный хук встал (true) или снят (false). UI-поток.</summary>
    public event Action<bool>? HookChanged;

    /// <summary>Только Caps Lock / Num Lock (код, отпущена ли) — для их индикатора, пока Raw Input снят. UI-поток.</summary>
    public event Action<int, bool>? LockKey;

    /// <param name="isFullscreen">Спереди полноэкранное окно (игра)? Зовётся на потоке хука на смене переднего окна и на самом перехвате — быстро, без UI.</param>
    public KeyInterceptService(Action<Action> post, Func<bool> isFullscreen) { _post = post; _isFullscreen = isFullscreen; }

    public bool Active { get { lock (_gate) return _thread != null; } }

    /// <summary>Клавиатурный хук сейчас стоит (в полноэкранном его нет, это норма).</summary>
    internal bool HookInstalled => _kb != IntPtr.Zero;

    /// <summary>Поставить/снять хук (идемпотентно). Снятие закрывает открытый переключатель без выбора.</summary>
    public void SetActive(bool active)
    {
        Thread? toJoin = null;
        lock (_gate)
        {
            if (_disposed || active == (_thread != null)) return;
            if (active)
            {
                _auto = new KeyIntercept();
                _startFailed = false;
                var ready = new ManualResetEventSlim(false);
                _thread = new Thread(() => Run(ready)) { IsBackground = true, Name = "key-intercept", Priority = ThreadPriority.AboveNormal };
                _thread.SetApartmentState(ApartmentState.STA);
                _thread.Start();
                ready.Wait(2000);
                if (_startFailed) { _thread = null; _threadId = 0; } // хук не встал: честно «не активен»
            }
            else
            {
                toJoin = _thread; _thread = null;
                if (_threadId != 0) PostThreadMessage(_threadId, WM_QUIT, UIntPtr.Zero, IntPtr.Zero);
                var a = _auto.Reset();
                if (a != InterceptAction.None) Raise(a);
            }
        }
        toJoin?.Join(1000);
    }

    private void Run(ManualResetEventSlim ready)
    {
        IntPtr fg = IntPtr.Zero;
        try
        {
            _threadId = GetCurrentThreadId();
            _proc = Callback;
            _fgProc = (h, ev, hwnd, obj, child, thread, time) => Reevaluate();
            fg = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _fgProc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
            bool ok = Reevaluate();
            if (!ok || fg == IntPtr.Zero) { _startFailed = true; Log.Write("key intercept: hook failed"); }
            ready.Set();
            if (_startFailed) return;
            while (GetMessage(out _, IntPtr.Zero, 0, 0) > 0) { }
        }
        catch (Exception ex) { Log.Write($"key intercept thread failed: {ex.GetType().Name}"); ready.Set(); }
        finally
        {
            if (fg != IntPtr.Zero) UnhookWinEvent(fg);
            if (_kb != IntPtr.Zero) { UnhookWindowsHookEx(_kb); _kb = IntPtr.Zero; RaiseHook(false); }
            lock (_gate) { if (_threadId == GetCurrentThreadId()) _threadId = 0; }
        }
    }

    /// <summary>Полноэкранное окно (игра) спереди — клавиатурный хук снимаем совсем, иначе (снова) ставим. Только на потоке хука, на смене переднего окна.</summary>
    private bool Reevaluate()
    {
        try
        {
            // свои окна (Start, переключатель, настройки) — не игра: хук не снимаем, а если его ещё нет (включили из настроек) — ставим сразу
            int fgPid = ForegroundPid.Get();
            try { if (fgPid != 0 && fgPid != Environment.ProcessId && !ForegroundElevation.IsStartHost(fgPid)) _lastRealPid = fgPid; } catch { }
            bool fs = fgPid != Environment.ProcessId && IsFullscreenSafe();
            if (fs && _kb != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_kb); _kb = IntPtr.Zero; RaiseHook(false);
                InterceptAction a; lock (_gate) a = _auto.Reset();
                if (a != InterceptAction.None) Raise(a);
            }
            else if (!fs && _kb == IntPtr.Zero)
            {
                _kb = SetWindowsHookEx(WH_KEYBOARD_LL, _proc!, GetModuleHandle(null), 0);
                if (_kb == IntPtr.Zero) { Log.Write("key intercept: keyboard hook failed"); return false; }
                RaiseHook(true);
            }
            return true;
        }
        catch (Exception ex) { Log.Write($"key intercept reevaluate failed: {ex.GetType().Name}"); return false; }
    }

    private static bool HigherSafe(int lastRealPid)
    {
        try { return ForegroundElevation.HigherThanUs(lastRealPid); } catch { return false; }
    }

    private bool IsFullscreenSafe()
    {
        try { return _isFullscreen(); } catch { return false; }
    }

    private IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (code >= 0)
            {
                var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                int msg = (int)wParam;
                bool down = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
                bool injected = (k.flags & LLKHF_INJECTED) != 0;
                InterceptResult r;
                bool altCtx = (k.flags & LLKHF_ALTDOWN) != 0;
                bool modKey = !injected && down && (k.vkCode is 0x5B or 0x5C or 0xA4 or 0xA5 or 0x12);
                bool first;
                lock (_gate) { if (_thread == null) return CallNextHookEx(IntPtr.Zero, code, wParam, lParam); first = modKey && !_auto.ModifierHeld; }
                if (k.vkCode is LockKeyTracker.VkCapital or LockKeyTracker.VkNumLock) RaiseLock((int)k.vkCode, !down);
                if (first) { _fsAtDown = IsFullscreenSafe(); _higherAtDown = HigherSafe(_lastRealPid); } // Probe и проверка прав — только на первом Win/Alt, не на каждой клавише
                lock (_gate)
                {
                    if (_thread == null) return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
                    r = _auto.OnKey((int)k.vkCode, down, injected, k.time, altCtx, modKey ? IsPhysicallyDown : null);
                }
                if (r.Action is InterceptAction.OpenStart or InterceptAction.OpenSwitcher && !KeyInterceptPolicy.AllowAction(r.Action, _fsAtDown, _higherAtDown)) // решение — по состоянию на нажатии Win/Alt
                {
                    // полноэкранное окно (игра) спереди: пусть работают обычные Win и Alt+Tab
                    lock (_gate) _auto.Reset();
                    return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
                }
                if (r.InjectMask) InjectMask();
                if (r.Action != InterceptAction.None) Raise(r.Action);
                if (r.Swallow) return (IntPtr)1;
            }
        }
        catch (Exception ex)
        {
            Log.Write($"key intercept callback failed: {ex.GetType().Name}");
            try { lock (_gate) _auto.Reset(); } catch { }
        }
        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    private static bool IsPhysicallyDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private void RaiseHook(bool on) => _post(() => { try { if (!_disposed) HookChanged?.Invoke(on); } catch (Exception ex) { Log.Write($"key intercept state failed: {ex.GetType().Name}"); } });
    private void RaiseLock(int key, bool isBreak) => _post(() => { try { if (!_disposed) LockKey?.Invoke(key, isBreak); } catch (Exception ex) { Log.Write($"key intercept lock failed: {ex.GetType().Name}"); } });

    private void Raise(InterceptAction a) => _post(() => { try { if (!_disposed) Requested?.Invoke(a); } catch (Exception ex) { Log.Write($"key intercept action failed: {ex.GetType().Name}"); } });

    /// <summary>Нажать и отпустить не назначенную 0xE8: Windows решит, что Win/Alt были частью сочетания.</summary>
    private static void InjectMask()
    {
        var down = new INPUT { type = 1, u = new INPUT_UNION { ki = new KEYBDINPUT { wVk = KeyIntercept.VkMask } } };
        var up = new INPUT { type = 1, u = new INPUT_UNION { ki = new KEYBDINPUT { wVk = KeyIntercept.VkMask, dwFlags = 2 } } };
        SendInput(2, new[] { down, up }, Marshal.SizeOf<INPUT>());
    }

    public void Dispose()
    {
        SetActive(false);
        lock (_gate) _disposed = true;
    }
}
