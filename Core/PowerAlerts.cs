using System;
using System.Collections.Generic;

namespace DynamicIsland.Core;

public enum PowerAlertKind { ChargingStarted, ChargingStopped, Low, Critical }

public readonly record struct PowerAlert(PowerAlertKind Kind, int Percent);

/// <summary>
/// Чистая логика уведомлений о питании (TV-40): когда сказать «зарядка», «отключена», «20%», «10%».
/// Без Win32 — покрыто тестами. Показывает каждое состояние один раз, пока уровень снова не поднимется.
/// Не потокобезопасна: вызывать из одного потока (UI).
/// </summary>
public sealed class PowerAlertTracker
{
    public const int LowPercent = 20, CriticalPercent = 10;
    /// <summary>Чтобы колебание 20↔21% не давало повторных сообщений, флаги сбрасываются только выше этого уровня.</summary>
    public const int ResetPercent = 25;

    private bool _known, _onAc;
    private int _percent = -1;
    private bool _lowShown, _criticalShown;

    /// <summary>Запомнить текущее состояние молча (при старте и после пробуждения), без сообщений.</summary>
    public void Baseline(int percent, bool onAc)
    {
        _known = true; _onAc = onAc; _percent = Math.Clamp(percent, 0, 100);
        _lowShown = !onAc && _percent <= LowPercent;       // уже разряжен при старте — не пугаем сообщением задним числом
        _criticalShown = !onAc && _percent <= CriticalPercent;
    }

    /// <summary>Пришло новое значение (любое из двух может быть null). Возвращает сообщения, которые нужно показать.</summary>
    public IReadOnlyList<PowerAlert> Update(int? percent, bool? onAc)
    {
        var res = new List<PowerAlert>(2);
        if (!_known) { Baseline(percent ?? 100, onAc ?? true); return res; }

        if (onAc is bool ac && ac != _onAc)
        {
            _onAc = ac;
            res.Add(new PowerAlert(ac ? PowerAlertKind.ChargingStarted : PowerAlertKind.ChargingStopped, _percent));
            if (ac) { _lowShown = _criticalShown = false; }
        }
        if (percent is int p)
        {
            p = Math.Clamp(p, 0, 100);
            _percent = p;
            if (_onAc || p > ResetPercent) { _lowShown = _criticalShown = false; }
            else if (p <= CriticalPercent && !_criticalShown)
            {
                _criticalShown = _lowShown = true;
                res.Add(new PowerAlert(PowerAlertKind.Critical, p));
            }
            else if (p <= LowPercent && !_lowShown)
            {
                _lowShown = true;
                res.Add(new PowerAlert(PowerAlertKind.Low, p));
            }
        }
        return res;
    }

    /// <summary>Тексты и важность уведомления.</summary>
    public static (string Title, string Body, string Glyph, IslandPriority Priority) Text(PowerAlert a) => a.Kind switch
    {
        PowerAlertKind.ChargingStarted => ("Зарядка подключена", $"Заряд {a.Percent}%", "", IslandPriority.Normal),
        PowerAlertKind.ChargingStopped => ("Зарядка отключена", $"Заряд {a.Percent}%", "", IslandPriority.Normal),
        PowerAlertKind.Low => ("Низкий заряд", $"Осталось {a.Percent}%", "", IslandPriority.Normal),
        _ => ("Заряд почти закончился", $"Осталось {a.Percent}%", "", IslandPriority.High),
    };
}

/// <summary>
/// Отсев при наблюдении за подключёнными Bluetooth-аудиоустройствами (TV-40): при старте наблюдателя Windows присылает
/// все уже подключённые устройства как «добавлены» — это не событие. Показываем только подключения после перечисления.
/// </summary>
public sealed class DeviceConnectFilter
{
    private readonly object _gate = new(); // события DeviceWatcher приходят из разных потоков пула
    private readonly HashSet<string> _connected = new(StringComparer.OrdinalIgnoreCase);
    private bool _sealed;

    /// <summary>Перечисление закончено: дальше «добавлено» — настоящее подключение.</summary>
    public void Seal() { lock (_gate) _sealed = true; }

    /// <summary>Устройство появилось: true — показать «подключено».</summary>
    public bool Added(string id) { lock (_gate) return _connected.Add(id) && _sealed; }

    public void Removed(string id) { lock (_gate) _connected.Remove(id); }

    public static (string Title, string Body, string Glyph) Text(string name) =>
        ("Наушники подключены", string.IsNullOrWhiteSpace(name) ? "Bluetooth" : name.Trim(), "");
}
