using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Devices.Radios;
using RadioKind2 = Windows.Devices.Radios.RadioKind;
using RadioState2 = Windows.Devices.Radios.RadioState;
using RadioKind = DynamicIsland.Core.RadioKind;
using RadioState = DynamicIsland.Core.RadioState;
using DynamicIsland.Core;

namespace DynamicIsland.Services;

/// <summary>
/// Тумблеры Wi-Fi и Bluetooth через Windows.Devices.Radios. Без прав администратора.
/// Ничего не делает, пока не позвали Refresh (открытие хаба) или Set (нажатие пользователя):
/// опроса и таймеров нет, подписка на StateChanged — только на радио, найденные при Refresh.
/// </summary>
public sealed class RadioService : IDisposable
{
    private readonly RadioToggles _state;
    private readonly Dictionary<RadioKind, Radio> _radios = new();
    private readonly object _gate = new();
    private bool _disposed;

    public RadioService(RadioToggles state) { _state = state; }

    /// <summary>Перечитать радио (асинхронно, на любом потоке; события Changed — с него же).</summary>
    public async Task RefreshAsync()
    {
        if (_disposed) return;
        try
        {
            var access = await Radio.RequestAccessAsync();
            var list = await Radio.GetRadiosAsync();
            var allowed = access == RadioAccessStatus.Allowed ? RadioAccessResult.Allowed : RadioAccessResult.Denied;
            foreach (var kind in new[] { RadioKind.WiFi, RadioKind.Bluetooth })
            {
                var want = kind == RadioKind.WiFi ? RadioKind2.WiFi : RadioKind2.Bluetooth;
                var radio = list.FirstOrDefault(r => r.Kind == want);
                Attach(kind, radio);
                _state.Update(kind, radio is null ? RadioState.None
                    : RadioToggles.FromAccess(allowed, radio.State == RadioState2.On));
            }
        }
        catch (Exception ex)
        {
            Log.Write($"radios refresh failed: {ex.GetType().Name}");
            foreach (var kind in new[] { RadioKind.WiFi, RadioKind.Bluetooth }) _state.Update(kind, RadioState.None);
        }
    }

    /// <summary>Явное действие пользователя: включить/выключить радио. true — получилось.</summary>
    public async Task<bool> SetAsync(RadioKind kind, bool on)
    {
        Radio? radio = null;
        if (_disposed || !_state.CanToggle(kind)) return false;
        lock (_gate) _radios.TryGetValue(kind, out radio);
        if (radio is null) return false;
        try
        {
            var res = await radio.SetStateAsync(on ? RadioState2.On : RadioState2.Off);
            return res == RadioAccessStatus.Allowed;
        }
        catch (Exception ex)
        {
            Log.Write($"radio set failed: {ex.GetType().Name}");
            return false;
        }
    }

    private void Attach(RadioKind kind, Radio? radio)
    {
        lock (_gate)
        {
        if (_radios.TryGetValue(kind, out var old))
        {
            if (ReferenceEquals(old, radio)) return;
            old.StateChanged -= OnStateChanged;
            _radios.Remove(kind);
        }
        if (radio is null) return;
        radio.StateChanged += OnStateChanged;
        _radios[kind] = radio;
        }
    }

    private void OnStateChanged(Radio sender, object args)
    {
        KeyValuePair<RadioKind, Radio>[] snap;
        lock (_gate) snap = _radios.ToArray();
        foreach (var kv in snap)
            if (ReferenceEquals(kv.Value, sender))
                _state.Update(kv.Key, new RadioState(true, _state.Get(kv.Key).Available, sender.State == RadioState2.On));
    }

    public void Dispose()
    {
        _disposed = true;
        lock (_gate)
        {
            foreach (var r in _radios.Values) r.StateChanged -= OnStateChanged;
            _radios.Clear();
        }
    }
}
