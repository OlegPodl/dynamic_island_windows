using System;

namespace DynamicIsland.Core;

public enum NetAlert { Lost, Restored }

/// <summary>
/// Сеть пропала/появилась (TV-47): чистая логика без Win32. Windows присылает пачку событий при переподключении Wi-Fi,
/// поэтому решение принимается не по событию, а по состоянию после паузы (дебаунс в сервисе): мигнуло и вернулось
/// за паузу — ничего не показываем. «Появилась» — только если до этого мы сами показали «пропала».
/// </summary>
public sealed class NetAlertTracker
{
    /// <summary>Пауза после последнего события, прежде чем верить состоянию сети.</summary>
    public static readonly TimeSpan Debounce = TimeSpan.FromSeconds(4);

    private readonly object _gate = new();
    private bool _available = true, _lostShown;

    /// <summary>Стартовое состояние молча (старт, включение в настройках).</summary>
    public void Baseline(bool available)
    {
        lock (_gate) { _available = available; _lostShown = false; }
    }

    /// <summary>Устоявшееся состояние после паузы. null — показывать нечего.</summary>
    public NetAlert? Settle(bool available)
    {
        lock (_gate)
        {
            if (available == _available) return null;
            _available = available;
            if (!available) { _lostShown = true; return NetAlert.Lost; }
            if (!_lostShown) return null;
            _lostShown = false;
            return NetAlert.Restored;
        }
    }

    public static (string Title, string Body, string Glyph, IslandPriority Priority) Text(NetAlert a) => a switch
    {
        NetAlert.Lost => ("Сеть пропала", "Нет подключения", "", IslandPriority.Normal),
        _ => ("Сеть появилась", "Подключение восстановлено", "", IslandPriority.Normal),
    };
}
