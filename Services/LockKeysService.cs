using System;
using System.Windows.Interop;
using System.Windows.Threading;
using DynamicIsland.Core;
using DynamicIsland.Interop;

namespace DynamicIsland.Services;

/// <summary>
/// HUD Caps Lock / Num Lock. Raw Input в окно пилюли, пока включено в настройках; выключено — не подписаны вовсе.
/// Ни таймеров, ни опроса. Создавать и Dispose в UI-потоке.
/// </summary>
public sealed class LockKeysService : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly LockKeyTracker _tracker = new();
    private HwndSource? _source;
    private IntPtr _hwnd;
    private readonly Func<IntPtr, bool> _register;
    private readonly Action _unregister;
    private bool _on, _disposed, _hookFeeds, _raw;

    /// <summary>Показать HUD (HudKind.CapsLock / NumLock; Percent 100 — вкл, 0 — выкл). В UI-потоке.</summary>
    public event Action<HudEvent>? Shown;

    public LockKeysService(Dispatcher dispatcher) : this(dispatcher, RawKeyboard.Register, RawKeyboard.Unregister) { }

    /// <summary>Для тестов: подписка на Raw Input подменяется.</summary>
    internal LockKeysService(Dispatcher dispatcher, Func<IntPtr, bool> register, Action unregister)
    {
        _dispatcher = dispatcher; _register = register; _unregister = unregister;
    }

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
        if (enabled) Resync();
        ApplyRaw();
    }

    /// <summary>
    /// Клавиатурный хук TV-144 встал/снят. Пока он стоит, Raw Input снят, а Caps/Num приходят через FeedKey: Windows не вызывает
    /// LL-хук процесса, подписанного на Raw Input клавиатуры, когда спереди его же окно (Start, переключатель, настройки).
    /// </summary>
    public void SetHookFeeds(bool feeds)
    {
        if (_disposed || feeds == _hookFeeds) return;
        _hookFeeds = feeds;
        if (_on) Resync();
        ApplyRaw();
    }

    /// <summary>Caps/Num из хука (UI-поток).</summary>
    public void FeedKey(int vk, bool isBreak) { if (_hookFeeds) Handle(vk, isBreak); }

    private void ApplyRaw()
    {
        bool want = _on && !_hookFeeds;
        if (want == _raw) return;
        if (!want) { _unregister(); _raw = false; return; }
        _raw = _register(_hwnd);
        if (!_raw) { _on = false; Log.Write("lockkeys: register failed"); }
    }

    private void Resync() =>
        _tracker.Sync(RawKeyboard.IsToggled(LockKeyTracker.VkCapital), RawKeyboard.IsToggled(LockKeyTracker.VkNumLock));

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == RawKeyboard.WM_INPUT && _raw && RawKeyboard.TryRead(lParam, out var vk, out var isBreak)) Handle(vk, isBreak);
        return IntPtr.Zero;
    }

    private void Handle(int vk, bool isBreak)
    {
        if (!_on || _disposed || (vk != LockKeyTracker.VkCapital && vk != LockKeyTracker.VkNumLock)) return;
        if (_tracker.OnKey(vk, isBreak, out var ev)) Publish(ev);
        // Отпускание — повод сверить модель с Windows (клавишу могли нажать, пока мы не слушали)
        if (isBreak) Resync();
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
