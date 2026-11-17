using System;
using System.Collections.Generic;
using System.Windows.Threading;
using DynamicIsland.Core;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Enumeration.Pnp;

namespace DynamicIsland.Services;

/// <summary>
/// Bluetooth-устройства и их заряд (TV-42): уведомление «Наушники подключены · 80%», событие изменения заряда
/// и предупреждение на 20%. Заряд наушников даёт Windows в свойстве PnP DEVPKEY_Bluetooth_Battery
/// ({104EA319-6EE2-4701-BD47-8DDBF425BBE5},2) на узле «Hands-Free AG». Только события: DeviceWatcher подключений
/// и PnpObjectWatcher по свойству; ни таймера, ни опроса. Создавать и Dispose в UI-потоке.
/// </summary>
public sealed class BtBatteryService : IDisposable
{
    private const string BatteryKey = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
    private readonly IslandQueue _queue;
    private readonly Func<bool> _isEnabled;
    private readonly Dispatcher _dispatcher;
    private readonly BtBatteryBook _book = new();
    private readonly DeviceConnectFilter _filter = new();
    private readonly object _gate = new();
    private readonly Dictionary<string, string> _addressById = new(StringComparer.OrdinalIgnoreCase);
    private DeviceWatcher? _connections;
    private PnpObjectWatcher? _battery;
    private readonly Ds4BatteryPoller _ds4;
    private volatile bool _disposed;

    public BtBatteryService(IslandQueue queue, Func<bool> isEnabled, Dispatcher dispatcher, Func<bool>? gamepadEnabled = null)
    {
        _queue = queue; _isEnabled = isEnabled; _dispatcher = dispatcher;
        _ds4 = new Ds4BatteryPoller(dispatcher, ReportPercent, gamepadEnabled ?? (() => true));
    }

    /// <summary>Подключённые сейчас устройства и их заряд (null — неизвестен).</summary>
    public IReadOnlyList<BtDevice> Devices => _book.Connected();

    /// <summary>Список устройств или заряд изменился. Приходит в UI-потоке.</summary>
    public event Action? Changed;

    /// <summary>Источник для других датчиков (геймпад, TV-43): сообщить заряд устройства по его адресу.</summary>
    internal void ReportPercent(string address, int percent) => Apply(_book.SetPercent(address, percent));

    public void Start()
    {
        try
        {
            _battery = PnpObject.CreateWatcher(PnpObjectType.Device, new[] { BatteryKey, "System.Devices.DeviceInstanceId" },
                "System.Devices.DeviceInstanceId:~<\"BTHENUM\"");
            _battery.Added += (_, o) => OnBattery(o.Id, o.Properties);
            _battery.Updated += (_, u) => OnBattery(u.Id, u.Properties);
            _battery.Start();
        }
        catch (Exception ex) { Log.Write($"bt battery watcher not started: {ex.Message}"); }

        try
        {
            var selector = BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected);
            _connections = DeviceInformation.CreateWatcher(selector);
            _connections.Added += (_, info) => OnConnected(info);
            _connections.Removed += (_, upd) => OnRemoved(upd.Id);
            _connections.EnumerationCompleted += (_, _) => { try { _filter.Seal(); } catch (Exception ex) { Log.Write($"bluetooth seal failed: {ex.Message}"); } };
            _connections.Start();
        }
        catch (Exception ex) { Log.Write($"bluetooth watcher not started: {ex.Message}"); }
    }

    private void OnBattery(string id, IReadOnlyDictionary<string, object> props)
    {
        try
        {
            if (_disposed || !props.TryGetValue(BatteryKey, out var v) || v == null) return;
            var addr = BtAddress.FromInstanceId(id);
            if (addr == null) return;
            Apply(_book.SetPercent(addr, Convert.ToInt32(v)));
        }
        catch (Exception ex) { Log.Write($"bt battery update failed: {ex.Message}"); }
    }

    private async void OnConnected(DeviceInformation info)
    {
        try
        {
            bool fresh = _filter.Added(info.Id); // true — настоящее подключение, не перечисление при старте
            using var dev = await BluetoothDevice.FromIdAsync(info.Id);
            if (dev == null || _disposed) return;
            var addr = BtAddress.FromUlong(dev.BluetoothAddress);
            var name = dev.Name;
            bool audio = dev.ClassOfDevice.MajorClass == BluetoothMajorClass.AudioVideo;
            lock (_gate) _addressById[info.Id] = addr;
            var percent = _book.Connect(addr, name);
            Post(() =>
            {
                if (Ds4Battery.LooksLikeDs4(name)) _ds4.Track(addr);
                if (fresh && audio && _isEnabled())
                {
                    var (title, body) = BtBatteryBook.ConnectedText(name, percent);
                    _queue.Enqueue(new IslandItem { AppName = "Bluetooth", Title = title, Body = body, Glyph = "" });
                }
                Changed?.Invoke();
            });
        }
        catch (Exception ex) { Log.Write($"bluetooth added failed: {ex.Message}"); }
    }

    private void OnRemoved(string id)
    {
        try
        {
            _filter.Removed(id);
            string? addr;
            lock (_gate) { _addressById.Remove(id, out addr); }
            if (addr == null) return;
            _book.Disconnect(addr);
            Post(() => { _ds4.Untrack(addr); Changed?.Invoke(); });
        }
        catch (Exception ex) { Log.Write($"bluetooth removed failed: {ex.Message}"); }
    }

    private void Apply(IReadOnlyList<BtBatteryEvent> events)
    {
        if (events.Count == 0) return;
        Post(() =>
        {
            foreach (var e in events)
            {
                if (e.Kind != BtBatteryEventKind.Low || !_isEnabled()) continue;
                var (title, body) = BtBatteryBook.LowText(e.Name, e.Percent);
                _queue.Enqueue(new IslandItem { AppName = "Bluetooth", Title = title, Body = body, Glyph = "" });
            }
            Changed?.Invoke();
        });
    }

    private void Post(Action a) => _dispatcher.BeginInvoke(new Action(() =>
    {
        try { if (!_disposed) a(); }
        catch (Exception ex) { Log.Write($"bt battery ui failed: {ex.Message}"); }
    }));

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _ds4.Dispose();
        try { if (_battery != null && (_battery.Status == DeviceWatcherStatus.Started || _battery.Status == DeviceWatcherStatus.EnumerationCompleted)) _battery.Stop(); } catch { }
        try { if (_connections != null && (_connections.Status == DeviceWatcherStatus.Started || _connections.Status == DeviceWatcherStatus.EnumerationCompleted)) _connections.Stop(); } catch { }
    }
}
