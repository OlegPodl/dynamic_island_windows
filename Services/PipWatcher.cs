using System;
using System.Runtime.InteropServices;
using System.Text;
using DynamicIsland.Core;
using DynamicIsland.Interop;

namespace DynamicIsland.Services;

/// <summary>
/// Следит за окном PiP браузера (TV-30) через WinEvent — без таймера опроса.
/// Постоянно висит один хук на DESTROY/SHOW/HIDE; хук LOCATIONCHANGE ставится только пока PiP найден
/// и только на процесс браузера. Запускать и вызывать с UI-потока (хукам нужен его цикл сообщений).
/// </summary>
internal sealed class PipWatcher : IDisposable
{
    private const uint EVENT_OBJECT_DESTROY = 0x8001, EVENT_OBJECT_HIDE = 0x8003, EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
    private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;

    // Делегаты держим в полях: иначе GC соберёт их, а нативный хук продолжит звать
    private readonly Native.WinEventDelegate _lifeProc;
    private readonly Native.WinEventDelegate _moveProc;
    private IntPtr _lifeHook, _moveHook;

    /// <summary>Окно PiP или IntPtr.Zero, если его нет.</summary>
    public IntPtr Source { get; private set; }
    /// <summary>Размер видимой области источника, пиксели. (0,0) — нет источника.</summary>
    public (int W, int H) SourceSize { get; private set; }

    /// <summary>PiP появился, исчез или изменил размер. Приходит на UI-поток. Читайте Source/SourceSize.</summary>
    public event Action? Changed;

    public PipWatcher()
    {
        _lifeProc = OnLife;
        _moveProc = OnMove;
    }

    public void Start()
    {
        if (_lifeHook != IntPtr.Zero) return;
        _lifeHook = Native.SetWinEventHook(EVENT_OBJECT_DESTROY, EVENT_OBJECT_HIDE, IntPtr.Zero, _lifeProc, 0, 0,
            Native.WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        Adopt(FindExisting()); // PiP мог быть открыт до запуска пилюли
    }

    public void Stop()
    {
        if (_lifeHook != IntPtr.Zero) { Native.UnhookWinEvent(_lifeHook); _lifeHook = IntPtr.Zero; }
        Drop();
    }

    public void Dispose() => Stop();

    /// <summary>Вывести исходное окно на передний план (клик по миниатюре).</summary>
    public bool Activate()
    {
        var h = Source;
        if (h == IntPtr.Zero || !GetWindowRect(h, out _)) return false; // окно уже закрыто
        Native.ActivateWindow(h);
        return true;
    }

    private void OnLife(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (!PipWindow.IsWindowEvent(hwnd, idObject, idChild)) return; // отсев до любых вызовов Win32
        if (ev == EVENT_OBJECT_DESTROY || ev == EVENT_OBJECT_HIDE)
        {
            if (hwnd == Source) Drop();
            return;
        }
        if (Source != IntPtr.Zero) return; // PiP уже есть, второе окно не берём
        if (IsPipWindow(hwnd)) Adopt(hwnd);
    }

    private void OnMove(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd != Source || !PipWindow.IsWindowEvent(hwnd, idObject, idChild)) return;
        var size = QuerySize(hwnd);
        if (size == SourceSize) return; // сдвиг окна нам не интересен, только смена размера
        SourceSize = size;
        Changed?.Invoke();
    }

    private void Adopt(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || hwnd == Source) return;
        Drop(raise: false);
        Source = hwnd;
        SourceSize = QuerySize(hwnd);
        GetWindowThreadProcessId(hwnd, out uint pid);
        _moveHook = Native.SetWinEventHook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE, IntPtr.Zero,
            _moveProc, pid, 0, Native.WINEVENT_OUTOFCONTEXT);
        Changed?.Invoke();
    }

    private void Drop(bool raise = true)
    {
        if (_moveHook != IntPtr.Zero) { Native.UnhookWinEvent(_moveHook); _moveHook = IntPtr.Zero; }
        if (Source == IntPtr.Zero) return;
        Source = IntPtr.Zero;
        SourceSize = (0, 0);
        if (raise) Changed?.Invoke();
    }

    private static IntPtr FindExisting()
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            if (IsWindowVisible(h) && IsPipWindow(h)) { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static bool IsPipWindow(IntPtr hwnd)
    {
        var cls = new StringBuilder(64);
        if (GetClassName(hwnd, cls, cls.Capacity) == 0 || !PipWindow.IsBrowserClass(cls.ToString())) return false;
        var title = new StringBuilder(64); // PiP-заголовок короткий; длиннее — точно не он
        GetWindowText(hwnd, title, title.Capacity);
        return PipWindow.IsPip(cls.ToString(), title.ToString());
    }

    private static (int W, int H) QuerySize(IntPtr hwnd) =>
        GetClientRect(hwnd, out var r) ? (r.right - r.left, r.bottom - r.top) : (0, 0);

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int left, top, right, bottom; }
    private delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
}
