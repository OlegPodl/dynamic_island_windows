using System;
using System.Collections.Generic;
using System.Threading;
using DynamicIsland.Core;
using DynamicIsland.Interop;

namespace DynamicIsland.Services;

/// <summary>
/// Индикатор камеры/микрофона (TV-64): кто сейчас использует устройство. Микрофон — активные сессии записи WASAPI,
/// камера — монитор активности сенсоров Media Foundation (ConsentStore в реестре на 25H2 больше не обновляется).
/// Только события ОС, без опроса и своих потоков; снимок перечитывается лишь когда ОС что-то сообщила.
/// Выключено — подписок нет вовсе.
/// </summary>
public sealed class CaptureIndicatorService : IDisposable
{
    private readonly Action<Action> _post;
    private readonly Func<IReadOnlyList<ICaptureSource>> _factory;
    private readonly object _gate = new();
    private readonly CaptureTracker _tracker = new();
    private IReadOnlyList<ICaptureSource> _sources = Array.Empty<ICaptureSource>();
    private bool _on, _disposed;
    private int _pending; // пачку событий ОС схлопываем в один пересчёт

    /// <summary>Приложение начало/перестало использовать камеру или микрофон. Вызывается через post (в UI-потоке).</summary>
    public event Action<CaptureChange>? Changed;

    /// <param name="post">Как доставить событие в UI-поток, например <c>a => dispatcher.BeginInvoke(a)</c>.</param>
    public CaptureIndicatorService(Action<Action> post)
        : this(post, () => new ICaptureSource[] { new CameraCaptureSource(), new MicCaptureSource() }) { }

    internal CaptureIndicatorService(Action<Action> post, Func<IReadOnlyList<ICaptureSource>> factory)
    {
        _post = post; _factory = factory;
    }

    /// <summary>Включить/выключить из настроек (CaptureIndicatorEnabled). Включение сразу сообщает, кто уже держит устройство.</summary>
    public void SetEnabled(bool enabled)
    {
        lock (_gate)
        {
            if (_disposed || enabled == _on) return;
            _on = enabled;
            if (!enabled) { StopSources(); return; }
        }
        // Подписка вне UI-потока: WASAPI/MF регистрируют колбэки из MTA
        ThreadPool.QueueUserWorkItem(_ =>
        {
            var sources = _factory();
            var started = new List<ICaptureSource>();
            foreach (var s in sources)
            {
                if (s.Start(Schedule)) started.Add(s);
                else s.Dispose();
            }
            lock (_gate)
            {
                if (!_on || _disposed) { foreach (var s in started) s.Dispose(); return; }
                _sources = started;
            }
            Rescan();
        });
    }

    /// <summary>Устройство занято хоть кем-то.</summary>
    public bool IsActive(CaptureDevice device) { lock (_gate) return _tracker.IsActive(device); }

    /// <summary>Кто держит устройство сейчас (имена для показа).</summary>
    public IReadOnlyList<string> Apps(CaptureDevice device) { lock (_gate) return _tracker.Apps(device); }

    private void Schedule()
    {
        if (Interlocked.Exchange(ref _pending, 1) == 1) return;
        ThreadPool.QueueUserWorkItem(_ => { Interlocked.Exchange(ref _pending, 0); Rescan(); });
    }

    internal void Rescan()
    {
        try
        {
            IReadOnlyList<ICaptureSource> sources;
            lock (_gate) { if (_disposed || !_on) return; sources = _sources; }
            foreach (var s in sources)
            {
                var apps = s.ActiveApps();
                lock (_gate)
                {
                    if (_disposed || !_on) return;
                    Publish(_tracker.Update(s.Device, apps));
                }
            }
        }
        catch (Exception ex) { Log.Write($"capture rescan failed: {ex.Message}"); }
    }

    private void StopSources()
    {
        foreach (var s in _sources) { try { s.Dispose(); } catch (Exception ex) { Log.Write($"capture stop failed: {ex.Message}"); } }
        _sources = Array.Empty<ICaptureSource>();
        // Выключили — всё, что было «вкл», гасим, чтобы UI не остался с горящим индикатором
        foreach (var d in new[] { CaptureDevice.Camera, CaptureDevice.Microphone })
            Publish(_tracker.Update(d, Array.Empty<string>()));
    }

    private void Publish(IReadOnlyList<CaptureChange> changes)
    {
        foreach (var c in changes)
            _post(() =>
            {
                try { if (!_disposed) Changed?.Invoke(c); }
                catch (Exception ex) { Log.Write($"capture changed failed: {ex.Message}"); }
            });
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            foreach (var s in _sources) { try { s.Dispose(); } catch { } }
            _sources = Array.Empty<ICaptureSource>();
            _disposed = true;
        }
    }
}
