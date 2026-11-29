using System;
using System.Collections.Generic;
using DynamicIsland.Core;
using DynamicIsland.Interop;
using Microsoft.Win32;

namespace DynamicIsland.Services;

/// <summary>
/// Индикатор камеры/микрофона (TV-64): кто сейчас использует устройство — по ConsentStore в HKCU
/// (LastUsedTimeStop = 0 у приложения, включая NonPackaged). Без опроса и без своих потоков: RegNotifyChangeKeyValue,
/// реестр перечитывается только когда Windows его меняет. Выключено — подписок нет вовсе.
/// </summary>
public sealed class CaptureIndicatorService : IDisposable
{
    public const string DefaultRoot = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore";
    private const string NonPackaged = "NonPackaged";

    private readonly string _root;
    private readonly Action<Action> _post;
    private readonly object _gate = new();
    private readonly CaptureTracker _tracker = new();
    private RegistryWatch? _camera, _mic;
    private bool _on, _disposed;

    /// <summary>Приложение начало/перестало использовать камеру или микрофон. Вызывается через post (в UI-потоке).</summary>
    public event Action<CaptureChange>? Changed;

    /// <param name="post">Как доставить событие в UI-поток, например <c>a => dispatcher.BeginInvoke(a)</c>.</param>
    /// <param name="root">Ветка HKCU с подключами webcam/microphone (в тестах — своя).</param>
    public CaptureIndicatorService(Action<Action> post, string root = DefaultRoot)
    {
        _post = post; _root = root;
    }

    /// <summary>Включить/выключить из настроек (CaptureIndicatorEnabled). Включение сразу сообщает, кто уже держит устройство.</summary>
    public void SetEnabled(bool enabled)
    {
        lock (_gate)
        {
            if (_disposed || enabled == _on) return;
            _on = enabled;
            if (enabled)
            {
                _camera = RegistryWatch.Start(_root + @"\webcam", () => Rescan(CaptureDevice.Camera));
                _mic = RegistryWatch.Start(_root + @"\microphone", () => Rescan(CaptureDevice.Microphone));
                if (_camera == null && _mic == null) Log.Write("capture: ConsentStore watch failed");
            }
            else
            {
                StopWatching();
            }
        }
        if (enabled) { Rescan(CaptureDevice.Camera); Rescan(CaptureDevice.Microphone); }
    }

    /// <summary>Устройство занято хоть кем-то.</summary>
    public bool IsActive(CaptureDevice device) { lock (_gate) return _tracker.IsActive(device); }

    /// <summary>Кто держит устройство сейчас (имена для показа).</summary>
    public IReadOnlyList<string> Apps(CaptureDevice device) { lock (_gate) return _tracker.Apps(device); }

    private void StopWatching()
    {
        _camera?.Dispose(); _camera = null;
        _mic?.Dispose(); _mic = null;
        // Выключили — всё, что было «вкл», гасим, чтобы UI не остался с горящим индикатором
        foreach (var d in new[] { CaptureDevice.Camera, CaptureDevice.Microphone })
            Publish(_tracker.Update(d, Array.Empty<CaptureEntry>()));
    }

    private void Rescan(CaptureDevice device)
    {
        try
        {
            lock (_gate)
            {
                if (_disposed || !_on) return;
                var watch = device == CaptureDevice.Camera ? _camera : _mic;
                if (watch == null) return;
                Publish(_tracker.Update(device, ReadEntries(watch.Key)));
            }
        }
        catch (Exception ex) { Log.Write($"capture rescan failed: {ex.Message}"); }
    }

    /// <summary>Снимок одной ветки устройства: пакетные приложения и подключи NonPackaged.</summary>
    internal static List<CaptureEntry> ReadEntries(RegistryKey device)
    {
        var list = new List<CaptureEntry>();
        foreach (var name in device.GetSubKeyNames())
        {
            using var sub = device.OpenSubKey(name, false);
            if (sub == null) continue;
            if (string.Equals(name, NonPackaged, StringComparison.OrdinalIgnoreCase))
            {
                foreach (var np in sub.GetSubKeyNames())
                {
                    using var app = sub.OpenSubKey(np, false);
                    if (app != null) list.Add(Entry(np, true, app));
                }
            }
            else list.Add(Entry(name, false, sub));
        }
        return list;
    }

    private static CaptureEntry Entry(string key, bool nonPackaged, RegistryKey k) =>
        new(key, nonPackaged, ReadQword(k, "LastUsedTimeStart"), ReadQword(k, "LastUsedTimeStop"));

    private static long ReadQword(RegistryKey k, string name) => k.GetValue(name) switch
    {
        long l => l,
        int i => i,
        _ => 0,
    };

    private void Publish(IReadOnlyList<CaptureChange> changes)
    {
        foreach (var c in changes)
        {
            Log.Write($"capture: {c.Device} {(c.Active ? "on" : "off")} {c.App}");
            _post(() =>
            {
                try { if (!_disposed) Changed?.Invoke(c); }
                catch (Exception ex) { Log.Write($"capture changed failed: {ex.Message}"); }
            });
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _camera?.Dispose(); _camera = null;
            _mic?.Dispose(); _mic = null;
            _disposed = true;
        }
    }
}
