using System;
using System.Windows.Interop;
using System.Windows.Threading;
using DynamicIsland.Core;
using DynamicIsland.Interop;
using Windows.Media.Devices;

namespace DynamicIsland.Services;

/// <summary>
/// Системный HUD (TV-39): громкость, микрофон, яркость. Только события Windows:
/// WASAPI-уведомления громкости/микрофона и PowerSetting яркости; ни таймера, ни опроса.
/// Системный индикатор Windows не трогаем. Создавать и Dispose в UI-потоке.
/// </summary>
public sealed class SystemHudService : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly HudFilter _filter = new();
    private readonly EndpointVolume _render = new(), _capture = new();
    private HwndSource? _source;
    private IntPtr _brightnessNotify;
    private volatile bool _disposed;

    /// <summary>Нужно показать HUD. Приходит в UI-потоке.</summary>
    public event Action<HudEvent>? Shown;

    public SystemHudService(Dispatcher dispatcher) => _dispatcher = dispatcher;

    /// <summary>Подписаться. hwnd — окно, получающее WM_POWERBROADCAST для яркости (окно пилюли).</summary>
    public void Start(IntPtr hwnd)
    {
        _render.Changed += (v, m) => Publish(HudKind.Volume, HudFilter.ToPercent(v), m);
        _capture.Changed += (v, m) => Publish(HudKind.Microphone, HudFilter.ToPercent(v), m);
        AttachDevices();
        MediaDevice.DefaultAudioRenderDeviceChanged += OnDeviceChanged;
        MediaDevice.DefaultAudioCaptureDeviceChanged += OnDeviceChanged;

        _source = HwndSource.FromHwnd(hwnd);
        _source?.AddHook(WndProc);
        _brightnessNotify = PowerSettings.Register(hwnd, PowerSettings.MonitorBrightness);
    }

    /// <summary>Переключить «без звука» устройства вывода по умолчанию (TV-44). В UI-потоке. null — нет устройства/ошибка.</summary>
    public bool? ToggleOutputMute() => _disposed ? null : _render.ToggleMute();

    private void OnDeviceChanged(object? sender, object e) =>
        _dispatcher.BeginInvoke(new Action(() => { if (!_disposed) AttachDevices(); }));

    private void AttachDevices()
    {
        // Базовый уровень записываем молча: смена наушников/микрофона не должна показывать HUD
        if (_render.Attach(true, out var rv, out var rm)) _filter.Baseline(HudKind.Volume, HudFilter.ToPercent(rv), rm);
        if (_capture.Attach(false, out var cv, out var cm)) _filter.Baseline(HudKind.Microphone, HudFilter.ToPercent(cv), cm);
    }

    private void Publish(HudKind kind, int percent, bool muted)
    {
        // Яркость: первое сообщение приходит сразу при регистрации (начальное значение) — молча в baseline, HUD не показываем
        bool show = kind == HudKind.Brightness
            ? _filter.AcceptAfterBaseline(kind, percent, muted, out var ev)
            : _filter.Accept(kind, percent, muted, out ev);
        if (_disposed || !show) return;
        _dispatcher.BeginInvoke(new Action(() =>
        {
            try { if (!_disposed) Shown?.Invoke(ev); }
            catch (Exception ex) { Log.Write($"hud shown failed: {ex.Message}"); }
        }));
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (PowerSettings.TryParse(msg, wParam, lParam, out var guid, out var value) && guid == PowerSettings.MonitorBrightness)
            Publish(HudKind.Brightness, value, false);
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        MediaDevice.DefaultAudioRenderDeviceChanged -= OnDeviceChanged;
        MediaDevice.DefaultAudioCaptureDeviceChanged -= OnDeviceChanged;
        _source?.RemoveHook(WndProc);
        PowerSettings.Unregister(_brightnessNotify);
        _render.Dispose();
        _capture.Dispose();
    }
}
