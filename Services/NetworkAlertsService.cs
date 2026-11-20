using System;
using System.Net.NetworkInformation;
using System.Threading;
using System.Windows.Threading;
using DynamicIsland.Core;

namespace DynamicIsland.Services;

/// <summary>
/// Сеть пропала/появилась (TV-47). Только событие NetworkChange.NetworkAvailabilityChanged; одноразовый таймер-дебаунс
/// заводится ТОЛЬКО после события (в простое таймера нет). Содержимое трафика и имена сетей не читаем.
/// Создавать и Dispose в UI-потоке.
/// </summary>
public sealed class NetworkAlertsService : IDisposable
{
    private readonly IslandQueue _queue;
    private readonly Func<bool> _isEnabled;
    private readonly Dispatcher _dispatcher;
    private readonly NetAlertTracker _tracker = new();
    private readonly object _gate = new();
    private Timer? _timer;
    private volatile bool _disposed;

    public NetworkAlertsService(IslandQueue queue, Func<bool> isEnabled, Dispatcher dispatcher)
    {
        _queue = queue; _isEnabled = isEnabled; _dispatcher = dispatcher;
    }

    public void Start()
    {
        _tracker.Baseline(NetworkInterface.GetIsNetworkAvailable());
        NetworkChange.NetworkAvailabilityChanged += OnChanged;
    }

    private void OnChanged(object? sender, NetworkAvailabilityEventArgs e)
    {
        if (_disposed) return;
        // Каждое событие переносит срабатывание: пачка событий — одно решение
        lock (_gate)
        {
            if (_disposed) return;
            _timer?.Dispose();
            _timer = new Timer(_ => Fire(), null, NetAlertTracker.Debounce, Timeout.InfiniteTimeSpan);
        }
    }

    private void Fire()
    {
        if (_disposed) return;
        try
        {
            bool now = NetworkInterface.GetIsNetworkAvailable();
            _dispatcher.BeginInvoke(new Action(() =>
            {
                if (_disposed) return;
                try
                {
                    // Состояние обновляем всегда, показываем только при включённой настройке
                    if (_tracker.Settle(now) is { } a && _isEnabled())
                    {
                        var (title, body, glyph, priority) = NetAlertTracker.Text(a);
                        _queue.Enqueue(new IslandItem { AppName = "Сеть", Title = title, Body = body, Glyph = glyph, Priority = priority });
                    }
                }
                catch (Exception ex) { Log.Write($"net alert failed: {ex.Message}"); }
            }));
        }
        catch (Exception ex) { Log.Write($"net alert read failed: {ex.Message}"); }
        finally
        {
            lock (_gate) { _timer?.Dispose(); _timer = null; }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        NetworkChange.NetworkAvailabilityChanged -= OnChanged;
        lock (_gate) { _timer?.Dispose(); _timer = null; }
    }
}
