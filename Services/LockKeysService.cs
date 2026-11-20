using System;
using System.Windows.Interop;
using System.Windows.Threading;
using DynamicIsland.Core;
using DynamicIsland.Interop;

namespace DynamicIsland.Services;

/// <summary>
/// HUD Caps Lock / Num Lock (TV-46). Raw Input в окно пилюли, пока включено в настройках; выключено — не подписаны вовсе.
/// Ни таймеров, ни опроса. Создавать и Dispose в UI-потоке.
/// </summary>
public sealed class LockKeysService : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly LockKeyTracker _tracker = new();
    private HwndSource? _source;
    private IntPtr _hwnd;
    private bool _on, _disposed;

    /// <summary>Показать HUD (HudKind.CapsLock / NumLock; Percent 100 — вкл, 0 — выкл). В UI-потоке.</summary>
    public event Action<HudEvent>? Shown;

    public LockKeysService(Dispatcher dispatcher) => _dispatcher = dispatcher;

    public void Start(IntPtr hwnd, bool enabled)
    {
        _hwnd = hwnd;
        _source = HwndSource.FromHwnd(hwnd);
        _source?.AddHook(WndProc);
        SetEnabled(enabled);
    }

    /// <summary>Включить/выключить из настроек. Выключено — Raw Input снят совсем.</summary>
    public void SetEnabled(bool enabled)
    {
        if (_disposed || enabled == _on) return;
        _on = enabled;
        if (enabled)
        {
            Resync();
            if (!RawKeyboard.Register(_hwnd)) { _on = false; Log.Write("lockkeys: register failed"); }
        }
        else RawKeyboard.Unregister();
    }

    private void Resync() =>
        _tracker.Sync(RawKeyboard.IsToggled(LockKeyTracker.VkCapital), RawKeyboard.IsToggled(LockKeyTracker.VkNumLock));

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == RawKeyboard.WM_INPUT && _on && RawKeyboard.TryRead(lParam, out var vk, out var isBreak)
            && (vk == LockKeyTracker.VkCapital || vk == LockKeyTracker.VkNumLock))
        {
            if (_tracker.OnKey(vk, isBreak, out var ev)) Publish(ev);
            // Отпускание — повод сверить модель с Windows (клавишу могли нажать, пока мы не слушали)
            if (isBreak) Resync();
        }
        return IntPtr.Zero;
    }

    private void Publish(HudEvent ev) =>
        _dispatcher.BeginInvoke(new Action(() =>
        {
            try { if (!_disposed) Shown?.Invoke(ev); }
            catch (Exception ex) { Log.Write($"lockkeys shown failed: {ex.Message}"); }
        }));

    public void Dispose()
    {
        if (_disposed) return;
        SetEnabled(false);
        _disposed = true;
        _source?.RemoveHook(WndProc);
    }
}
