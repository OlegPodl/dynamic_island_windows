using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using DynamicIsland.Core;
using DynamicIsland.Interop;

namespace DynamicIsland.Services;

/// <summary>
/// Заряд DualShock 4 (TV-43): раз в 5 минут и один раз вскоре после подключения. Таймер существует ТОЛЬКО пока DS4 подключён;
/// сам геймпад мы не пишем (лампочка, вибрация), только читаем отчёт. Создавать и Dispose в UI-потоке.
/// </summary>
internal sealed class Ds4BatteryPoller : IDisposable
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5), FirstDelay = TimeSpan.FromSeconds(3);
    private readonly Dispatcher _dispatcher;
    private readonly Action<string, int> _report;
    private readonly Func<bool> _isEnabled;
    private DispatcherTimer? _timer;
    private string? _address;
    private int _reading;
    private bool _disposed;

    public Ds4BatteryPoller(Dispatcher dispatcher, Action<string, int> report, Func<bool> isEnabled)
    {
        _dispatcher = dispatcher; _report = report; _isEnabled = isEnabled;
    }

    /// <summary>Геймпад с этим адресом подключён: читаем вскоре и потом по таймеру.</summary>
    public void Track(string address)
    {
        if (_disposed) return;
        _address = address;
        _timer ??= new DispatcherTimer(DispatcherPriority.Background, _dispatcher);
        _timer.Tick -= OnTick;
        _timer.Tick += OnTick;
        _timer.Interval = FirstDelay;
        _timer.Start();
    }

    /// <summary>Геймпад отключился: таймер снимаем совсем.</summary>
    public void Untrack(string address)
    {
        if (!string.Equals(_address, address, StringComparison.OrdinalIgnoreCase)) return;
        _address = null;
        _timer?.Stop();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (_timer != null) _timer.Interval = Interval; // после первого раза — редкий режим
        var addr = _address;
        if (addr == null || _disposed || !_isEnabled()) return;
        if (Interlocked.Exchange(ref _reading, 1) == 1) return; // предыдущее чтение ещё идёт
        Task.Run(() =>
        {
            try
            {
                foreach (var path in Ds4Hid.FindPaths())
                    if (Ds4Hid.TryReadBattery(path, 2500, out var percent, out _))
                    {
                        _dispatcher.BeginInvoke(new Action(() => { if (!_disposed && _address == addr) _report(addr, percent); }));
                        break;
                    }
            }
            catch (Exception ex) { Log.Write($"ds4 battery failed: {ex.GetType().Name}"); }
            finally { Interlocked.Exchange(ref _reading, 0); }
        });
    }

    public void Dispose()
    {
        _disposed = true;
        _timer?.Stop();
        _timer = null;
    }
}
