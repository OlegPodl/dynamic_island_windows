using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DynamicIsland.Core;

/// <summary>Подключённое Bluetooth-устройство и его заряд (null — неизвестен).</summary>
public sealed record BtDevice(string Address, string Name, int? Percent);

public enum BtBatteryEventKind { Changed, Low }

public readonly record struct BtBatteryEvent(BtBatteryEventKind Kind, string Address, string Name, int Percent);

/// <summary>Bluetooth-адрес в одном виде: 12 шестнадцатеричных цифр заглавными.</summary>
public static class BtAddress
{
    public static string FromUlong(ulong a) => (a & 0xFFFFFFFFFFFF).ToString("X12", CultureInfo.InvariantCulture);

    /// <summary>Адрес из InstanceId PnP-узла: «BTHENUM\DEV_AFE833A5ABFA\…» или «…\7&amp;AF82EBE&amp;0&amp;4873CBC6FCB5_C00000000».
    /// null — адреса в строке нет.</summary>
    public static string? FromInstanceId(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        int i = id.IndexOf("DEV_", StringComparison.OrdinalIgnoreCase);
        if (i >= 0 && Hex12(id, i + 4)) return id.Substring(i + 4, 12).ToUpperInvariant();
        // Узлы служб: последняя часть пути «7&XXXX&0&<адрес>_C00000000»
        int bs = id.LastIndexOf('\\');
        int amp = bs >= 0 ? id.LastIndexOf('&') : -1;
        if (amp >= 0 && Hex12(id, amp + 1) && id.Length > amp + 13 && id[amp + 13] == '_') return id.Substring(amp + 1, 12).ToUpperInvariant();
        return null;
    }

    private static bool Hex12(string s, int start)
    {
        if (start < 0 || start + 12 > s.Length) return false;
        for (int k = start; k < start + 12; k++) if (!Uri.IsHexDigit(s[k])) return false;
        return true;
    }
}

/// <summary>
/// Заряд подключённых Bluetooth-устройств (TV-42, дальше им же пользуется TV-43 для геймпада).
/// Чистая логика без Win32: помнит последний известный заряд каждого устройства, подключённые устройства,
/// выдаёт события «заряд изменился» и «≤20%» (один раз за подключение, повтор — выше 25%).
/// Потокобезопасна: события PnP и DeviceWatcher приходят из потоков пула.
/// </summary>
public sealed class BtBatteryBook
{
    public const int LowPercent = 20, ResetPercent = 25;
    private readonly object _gate = new();
    private readonly Dictionary<string, int> _percent = new(StringComparer.OrdinalIgnoreCase); // последний известный, даже без подключения
    private readonly Dictionary<string, string> _connected = new(StringComparer.OrdinalIgnoreCase); // адрес → имя
    private readonly HashSet<string> _lowShown = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Устройство подключилось; возвращает известный заряд (может быть устаревшим — с прошлого подключения).</summary>
    public int? Connect(string address, string name)
    {
        lock (_gate)
        {
            _connected[address] = name;
            _lowShown.Remove(address);
            if (_percent.TryGetValue(address, out var p))
            {
                if (p <= LowPercent) _lowShown.Add(address); // уже мало при подключении — отдельно не пугаем, процент виден в «подключено»
                return p;
            }
            return null;
        }
    }

    public void Disconnect(string address)
    {
        lock (_gate) { _connected.Remove(address); _lowShown.Remove(address); }
    }

    /// <summary>Новое значение заряда. События — только для подключённых устройств и только если значение изменилось.</summary>
    public IReadOnlyList<BtBatteryEvent> SetPercent(string address, int percent)
    {
        percent = Math.Clamp(percent, 0, 100);
        var res = new List<BtBatteryEvent>(2);
        lock (_gate)
        {
            bool changed = !_percent.TryGetValue(address, out var old) || old != percent;
            _percent[address] = percent;
            if (!_connected.TryGetValue(address, out var name)) return res;
            if (percent > ResetPercent) _lowShown.Remove(address);
            if (changed) res.Add(new BtBatteryEvent(BtBatteryEventKind.Changed, address, name, percent));
            if (percent <= LowPercent && _lowShown.Add(address))
                res.Add(new BtBatteryEvent(BtBatteryEventKind.Low, address, name, percent));
        }
        return res;
    }

    public int? PercentOf(string address)
    {
        lock (_gate) return _percent.TryGetValue(address, out var p) ? p : null;
    }

    /// <summary>Подключённые сейчас устройства с известным зарядом (для главного экрана).</summary>
    public IReadOnlyList<BtDevice> Connected()
    {
        lock (_gate)
            return _connected
                .Select(kv => new BtDevice(kv.Key, kv.Value, _percent.TryGetValue(kv.Key, out var p) ? p : null))
                .OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static string BatteryText(int? percent) => percent is int p ? $"{p}%" : "";

    /// <summary>Тексты уведомлений.</summary>
    public static (string Title, string Body) ConnectedText(string name, int? percent)
    {
        var n = string.IsNullOrWhiteSpace(name) ? "Bluetooth" : name.Trim();
        return ("Наушники подключены", percent is int p ? $"{n} · {p}%" : n);
    }

    public static (string Title, string Body) LowText(string name, int percent) =>
        ("Низкий заряд устройства", $"{(string.IsNullOrWhiteSpace(name) ? "Bluetooth" : name.Trim())} · {percent}%");
}
