using System;
using System.Collections.Generic;
using System.Linq;

namespace DynamicIsland.Core;

/// <summary>
/// «Не беспокоить» на время рабочей фазы Pomodoro: уведомления других приложений не всплывают, копится счётчик,
/// после фазы — одна сводка. Хранит только id/имя приложений и числа — текст уведомлений не сохраняется.
/// Переходы ловятся по уже существующему событию Pomodoro.Changed, своих таймеров нет. Потокобезопасно.
/// </summary>
public sealed class PomodoroQuiet
{
    /// <summary>Сколько разных приложений различаем в сводке; остальные идут только в общий счёт.</summary>
    public const int MaxApps = 20;

    /// <summary>Сколько приложений называем в теле сводки; остальные — «и ещё K».</summary>
    public const int ShownApps = 3;

    private readonly object _lock = new();
    private readonly List<(string Id, string Name, int Count)> _apps = new();
    private bool _active;
    private int _total;

    /// <summary>Глушим ли сейчас: включено в настройках, таймер идёт (не пауза и не простой) и это рабочая фаза.</summary>
    public static bool IsActive(bool setting, PomodoroState state, PomodoroPhase phase) =>
        setting && state == PomodoroState.Running && phase == PomodoroPhase.Work;

    public int Count { get { lock (_lock) return _total; } }

    /// <summary>
    /// Уведомление пришло: true — оно подавлено (и посчитано), false — тишины нет, показывать как обычно.
    /// </summary>
    public bool TryRecord(string? appId, string? appName)
    {
        lock (_lock)
        {
            if (!_active) return false;
            _total++;
            var id = appId ?? "";
            int i = _apps.FindIndex(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) _apps[i] = (_apps[i].Id, _apps[i].Name, _apps[i].Count + 1);
            else if (_apps.Count < MaxApps) _apps.Add((id, string.IsNullOrWhiteSpace(appName) ? (id.Length > 0 ? id : "Приложение") : appName.Trim(), 1));
            return true;
        }
    }

    /// <summary>
    /// Состояние тишины могло измениться (Pomodoro.Changed, смена настройки). Переход «глушим -> не глушим» при непустом счёте
    /// отдаёт сводку (заголовок, текст) и обнуляет счёт; иначе null. При выключении без накопленного — просто сброс.
    /// </summary>
    public (string Title, string Body)? Update(bool active)
    {
        lock (_lock)
        {
            bool was = _active;
            _active = active;
            if (active || !was) return null; // тишина началась или её и не было — сводки нет
            var summary = _total > 0 ? Summary(_total, _apps) : ((string, string)?)null;
            _total = 0; _apps.Clear();
            return summary;
        }
    }

    /// <summary>Текст сводки. Приложения — по убыванию числа, при равенстве — в порядке прихода.</summary>
    public static (string Title, string Body) Summary(int total, IReadOnlyList<(string Id, string Name, int Count)> apps)
    {
        var title = $"Пока шёл фокус: {total} {Plural(total)}";
        var ordered = apps.Select((a, i) => (a, i)).OrderByDescending(x => x.a.Count).ThenBy(x => x.i).Select(x => x.a).ToList();
        var parts = ordered.Take(ShownApps).Select(a => $"{a.Name} ×{a.Count}").ToList();
        int more = ordered.Count - ShownApps;
        if (more > 0) parts.Add($"и ещё {more}");
        return (title, string.Join(", ", parts));
    }

    /// <summary>уведомление / уведомления / уведомлений.</summary>
    public static string Plural(int n)
    {
        int m100 = n % 100, m10 = n % 10;
        if (m100 is >= 11 and <= 14) return "уведомлений";
        return m10 switch { 1 => "уведомление", 2 or 3 or 4 => "уведомления", _ => "уведомлений" };
    }
}
