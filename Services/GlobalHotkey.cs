using System;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using DynamicIsland.Core;

namespace DynamicIsland.Services;

/// <summary>
/// Одно глобальное сочетание (на экземпляр) через RegisterHotKey: Windows присылает WM_HOTKEY в окно пилюли.
/// Ни хуков клавиатуры, ни опроса — в простое ноль работы.
/// </summary>
internal sealed class GlobalHotkey : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_NOREPEAT = 0x4000; // зажатая клавиша не шлёт повторы
    public const int ToggleId = 0x4449;       // «DI»; своё окно — свои id
    public const int ScreenTextId = 0x444A;
    public const int MicMuteId = 0x444B;
    public const int StartId = 0x444F;
    public const int SwitcherId = 0x4450;
    public const int PlayPauseId = 0x444C;
    public const int NextTrackId = 0x444D;
    public const int PrevTrackId = 0x444E;

    private readonly int _id;

    private readonly IntPtr _hwnd;
    private readonly HwndSource? _source;
    private bool _registered;
    private HotkeyGesture? _desired; // что просил пользователь (для Resume после Suspend)

    public event Action? Pressed;

    /// <summary>Текущее зарегистрированное сочетание; null — нет (выключено или занято).</summary>
    public HotkeyGesture? Current { get; private set; }

    /// <summary>Почему не удалось в последний раз; null — всё в порядке.</summary>
    public string? Error { get; private set; }

    public GlobalHotkey(IntPtr hwnd, int id = ToggleId)
    {
        _id = id;
        _hwnd = hwnd;
        _source = HwndSource.FromHwnd(hwnd);
        _source?.AddHook(WndProc);
    }

    /// <summary>Снимает старое сочетание и ставит новое. null — просто выключить. false — занято или не годится.</summary>
    public bool Set(HotkeyGesture? gesture)
    {
        Unregister();
        Error = null;
        _desired = gesture;
        if (gesture == null) return true;
        // Стендовая копия не занимает сочетание ни при старте, ни из окна настроек, ни после Resume
        if (BlockReason(BenchMode.IsOn) is { } reason)
        {
            Error = reason;
            return false;
        }
        if (!gesture.IsValid)
        {
            Error = "Сочетание не подходит: нужна клавиша и хотя бы Ctrl, Alt или Win";
            return false;
        }

        if (!RegisterHotKey(_hwnd, _id, (uint)gesture.Modifiers | MOD_NOREPEAT, (uint)gesture.VirtualKey))
        {
            int err = Marshal.GetLastWin32Error();
            Error = err == 1409 // ERROR_HOTKEY_ALREADY_REGISTERED
                ? $"{gesture} уже занято другой программой или Windows"
                : $"Не удалось назначить {gesture} (ошибка {err})";
            Log.Write($"hotkey: {Error}");
            return false;
        }

        _registered = true;
        Current = gesture;
        Log.Write($"hotkey: {gesture} registered");
        return true;
    }

    /// <summary>Почему регистрировать нельзя; null — можно.</summary>
    internal static string? BlockReason(bool bench) =>
        bench ? $"стендовый режим ({BenchMode.Variable}=1), сочетание не регистрируется" : null;

    /// <summary>Временно снять (пока в настройках ловим новое сочетание, иначе Windows не отдаст его окну).</summary>
    public void Suspend() => Unregister();

    /// <summary>Вернуть сочетание после Suspend.</summary>
    public bool Resume() => Set(_desired);

    private void Unregister()
    {
        if (_registered) UnregisterHotKey(_hwnd, _id);
        _registered = false;
        Current = null;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == _id)
        {
            handled = true;
            Pressed?.Invoke();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Unregister();
        _source?.RemoveHook(WndProc);
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
