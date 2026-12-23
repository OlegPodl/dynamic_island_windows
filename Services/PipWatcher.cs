using System;
using System.Runtime.InteropServices;
using System.Text;
using DynamicIsland.Core;
using DynamicIsland.Interop;

namespace DynamicIsland.Services;

/// <summary>
/// Следит за окном PiP браузера через WinEvent — без таймера опроса.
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
        if (IsHidden) Show(); // не оставляем чужое окно за экраном, если пилюля закрылась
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

    /// <summary>PiP сейчас уведён за экран нашим Hide().</summary>
    public bool IsHidden { get; private set; }
    private (int X, int Y)? _saved;

    /// <summary>Спрятать настоящее окно PiP: уводим за экран, окно остаётся живым для миниатюры, звук идёт.</summary>
    public bool Hide()
    {
        var h = Source;
        if (h == IntPtr.Zero || IsHidden || !GetWindowRect(h, out var r)) return false;
        _saved = (r.left, r.top);
        IsHidden = SetWindowPos(h, IntPtr.Zero, PipWindow.ParkCoord, PipWindow.ParkCoord, 0, 0, SWP_MOVE_ONLY);
        return IsHidden;
    }

    /// <summary>Вернуть окно на прежнее место (или в угол экрана, если места уже нет). Без активации.</summary>
    public bool Show()
    {
        var h = Source;
        IsHidden = false;
        if (h == IntPtr.Zero || !GetWindowRect(h, out var r)) { _saved = null; return false; }
        var work = new RECT();
        if (!SystemParametersInfo(SPI_GETWORKAREA, 0, ref work, 0)) work = new RECT { right = 1920, bottom = 1080 };
        var (x, y) = PipWindow.RestorePoint(_saved, r.right - r.left, r.bottom - r.top, work.left, work.top, work.right, work.bottom);
        _saved = null;
        return SetWindowPos(h, IntPtr.Zero, x, y, 0, 0, SWP_MOVE_ONLY);
    }

    /// <summary>Вернуть видео во вкладку браузера и закрыть PiP (кнопка «Вернуться на вкладку»; запасной путь —
    /// передний план окна браузера). Вызывать из действия пользователя. PiP при этом закрывается, Source сбросится событием.</summary>
    public System.Threading.Tasks.Task<bool> ReturnToTabAsync()
    {
        var h = Source;
        if (h == IntPtr.Zero) return System.Threading.Tasks.Task.FromResult(false);
        IsHidden = false; _saved = null; // окно будет подведено под курсор и закрыто — прежнее место неважно
        return System.Threading.Tasks.Task.Run(() => PipReturn.ToTab(h));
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
        // Окно нашли уже за экраном (пилюля упала, пока оно было спрятано) — вернуть, иначе пользователь его потеряет
        if (GetWindowRect(hwnd, out var rr) && PipWindow.IsParked(rr.left, rr.top)) { IsHidden = true; _saved = null; Show(); }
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
        IsHidden = false; _saved = null; // окно закрыто — прятать больше нечего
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
        if (!PipWindow.IsPip(cls.ToString(), title.ToString())) return false;
        GetWindowThreadProcessId(hwnd, out uint pid);
        return PipWindow.IsPipOwner(FullscreenState.ImagePath((int)pid)); // класс и заголовок подделать может любое окно
    }

    private static (int W, int H) QuerySize(IntPtr hwnd) =>
        GetClientRect(hwnd, out var r) ? (r.right - r.left, r.bottom - r.top) : (0, 0);

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int left, top, right, bottom; }
    private const uint SWP_MOVE_ONLY = PipWindow.ForeignMoveFlags;
    private const uint SPI_GETWORKAREA = 0x0030;
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool SystemParametersInfo(uint action, uint param, ref RECT r, uint ini);
    private delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
}
