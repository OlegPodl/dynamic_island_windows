using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace DynamicIsland.Core;

/// <summary>Один день статистики: секунды по приложениям и по играм (игры — из детектора TV-111, отдельной категорией).</summary>
public sealed class ScreenTimeDay
{
    public Dictionary<string, long> Apps { get; set; } = new();
    public Dictionary<string, long> Games { get; set; } = new();
}

/// <summary>Строка рейтинга: имя и секунды.</summary>
public readonly record struct ScreenTimeRow(string Name, long Seconds);

/// <summary>
/// Журнал экранного времени: день (yyyy-MM-dd) → секунды по именам exe. Только имена, без заголовков окон.
/// Чистые данные: хранение 30 дней, не больше 200 имён в день и 4 МБ файла — журнал не раздувается,
/// битый или подложенный файл не ломает приложение.
/// </summary>
public sealed class ScreenTimeLog
{
    public const int KeepDays = 30;
    public const int MaxNamesPerDay = 200;
    public const int MaxNameLength = 64;
    public const int MaxFileBytes = 4 * 1024 * 1024;
    /// <summary>Сутки с запасом: больше секунд в день набраться не может.</summary>
    public const long MaxSecondsPerDay = 86400;
    public const string OtherName = "Прочее";

    private readonly SortedDictionary<string, ScreenTimeDay> _days = new(StringComparer.Ordinal);

    public static string DayKey(DateTime local) => local.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    public bool IsEmpty => _days.Count == 0;
    public IReadOnlyCollection<string> Days => _days.Keys;

    /// <summary>Добавить секунды. Имя чистится (управляющие символы убраны, длина ограничена), день не превышает суток.</summary>
    public void Add(string day, string name, long seconds, bool game)
    {
        if (seconds <= 0 || !IsDayKey(day)) return;
        name = CleanName(name);
        if (!_days.TryGetValue(day, out var d)) _days[day] = d = new ScreenTimeDay();
        var map = game ? d.Games : d.Apps;
        if (!map.ContainsKey(name) && map.Count >= MaxNamesPerDay) name = OtherName; // лишние имена сливаем в «Прочее»
        long total = d.Apps.Values.Sum() + d.Games.Values.Sum();
        if (total >= MaxSecondsPerDay) return;
        seconds = Math.Min(seconds, MaxSecondsPerDay - total);
        map[name] = map.TryGetValue(name, out var cur) ? cur + seconds : seconds;
    }

    /// <summary>Убрать дни старше KeepDays от today (локальной даты).</summary>
    public bool Prune(DateTime today)
    {
        var limit = DayKey(today.Date.AddDays(-(KeepDays - 1)));
        var old = _days.Keys.Where(k => string.CompareOrdinal(k, limit) < 0).ToList();
        foreach (var k in old) _days.Remove(k);
        return old.Count > 0;
    }

    public void Clear() => _days.Clear();

    /// <summary>Рейтинг за последние days дней (1 — сегодня, 7 — неделя), игры или приложения, top строк по убыванию.</summary>
    public List<ScreenTimeRow> Top(DateTime today, int days, bool games, int top)
    {
        var from = DayKey(today.Date.AddDays(-(Math.Clamp(days, 1, KeepDays) - 1)));
        var sum = new Dictionary<string, long>();
        foreach (var (k, d) in _days)
        {
            if (string.CompareOrdinal(k, from) < 0 || string.CompareOrdinal(k, DayKey(today)) > 0) continue;
            foreach (var (n, s) in games ? d.Games : d.Apps) sum[n] = sum.TryGetValue(n, out var c) ? c + s : s;
        }
        return sum.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal)
            .Take(Math.Max(0, top)).Select(p => new ScreenTimeRow(p.Key, p.Value)).ToList();
    }

    /// <summary>Всего секунд за последние days дней (приложения + игры).</summary>
    public long Total(DateTime today, int days) =>
        Top(today, days, false, int.MaxValue).Sum(r => r.Seconds) + Top(today, days, true, int.MaxValue).Sum(r => r.Seconds);

    public string ToJson() => JsonSerializer.Serialize(_days);

    /// <summary>Прочитать журнал; любой сбой или слишком большой файл — пустой журнал.</summary>
    public static ScreenTimeLog FromJson(string? json)
    {
        var log = new ScreenTimeLog();
        if (string.IsNullOrWhiteSpace(json) || json.Length > MaxFileBytes) return log;
        try
        {
            var raw = JsonSerializer.Deserialize<Dictionary<string, ScreenTimeDay>>(json);
            if (raw == null) return log;
            foreach (var (day, d) in raw)
            {
                if (d == null || !IsDayKey(day)) continue;
                foreach (var (n, s) in d.Apps ?? new()) log.Add(day, n, s, false);
                foreach (var (n, s) in d.Games ?? new()) log.Add(day, n, s, true);
            }
        }
        catch { return new ScreenTimeLog(); }
        return log;
    }

    private static bool IsDayKey(string? s) =>
        s is { Length: 10 } && DateTime.TryParseExact(s, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out _);

    internal static string CleanName(string? name)
    {
        var s = SafeText.Clean(name, MaxNameLength);
        return s.Length == 0 ? OtherName : s;
    }

}

/// <summary>
/// Автомат учёта: кто сейчас спереди и с какого момента. Без таймеров — считает на смене окна, паузе, сохранении.
/// Простой: без ввода дольше IdleLimit время не считается — кроме плеера (идёт воспроизведение в этом окне).
/// Игры: время игровой сессии кладёт сам детектор (AddGame), а пока спереди окно игры, автомат его не копит — без двойного счёта.
/// </summary>
public sealed class ScreenTimeTracker
{
    public static readonly TimeSpan IdleLimit = TimeSpan.FromMinutes(5);
    /// <summary>Один непрерывный отрезок дольше этого не верим (сон без события и т.п.).</summary>
    public static readonly TimeSpan MaxInterval = TimeSpan.FromHours(12);

    private readonly ScreenTimeLog _log;
    private string? _cur;
    private bool _curGame;
    private DateTime _since;
    /// <summary>Конец засчитываемого времени текущего отрезка, если проверка простоя (Sample) нашла простой; null — простоя не видели.</summary>
    private DateTime? _capEnd;

    public ScreenTimeTracker(ScreenTimeLog log) { _log = log; }

    public string? Current => _cur;
    public bool Dirty { get; private set; }

    /// <summary>Смена переднего окна: закрыть прошлый отрезок, открыть новый. isGame — окно игры из активной игровой сессии.</summary>
    public void Foreground(string? name, DateTime now, TimeSpan idle, bool player, bool isGame)
    {
        Close(now, idle, player);
        _cur = name == null ? ScreenTimeLog.OtherName : name;
        _since = now;
        _curGame = isGame;
        _capEnd = null;
    }

    /// <summary>Игровая сессия началась на текущем окне: хвост до этого момента — обычное приложение, дальше окно считается игрой.</summary>
    public void MarkGame(DateTime now, TimeSpan idle, bool player)
    {
        if (_cur == null) return;
        Close(now, idle, player);
        _since = now;
        _curGame = true;
        _capEnd = null;
    }

    /// <summary>Блокировка, сон, выключение учёта: закрыть отрезок, дальше не считаем до Resume.</summary>
    public void Pause(DateTime now, TimeSpan idle, bool player)
    {
        Close(now, idle, player);
        _cur = null;
    }

    /// <summary>Вернулись (разблокировка, пробуждение): отсчёт нового отрезка с этой минуты.</summary>
    public void Resume(string? name, DateTime now, bool isGame)
    {
        _cur = name == null ? ScreenTimeLog.OtherName : name;
        _since = now;
        _curGame = isGame;
        _capEnd = null;
    }

    /// <summary>Закрыть отрезок и сразу открыть тот же (перед сохранением на диск).</summary>
    public void Checkpoint(DateTime now, TimeSpan idle, bool player)
    {
        if (_cur == null) return;
        Close(now, idle, player);
        _since = now;
        _capEnd = null;
    }

    /// <summary>Игровая сессия кончилась: её длительность — игре.</summary>
    public void GameEnded(string name, TimeSpan played, DateTime now)
    {
        long s = (long)played.TotalSeconds;
        if (s <= 0) return;
        _log.Add(ScreenTimeLog.DayKey(now), name, s, true);
        Dirty = true;
    }

    public void MarkClean() => Dirty = false;

    /// <summary>
    /// Проверка простоя по одноразовому таймеру, пока окно спереди (раз в IdleLimit): ввод на смене окна (клик) обнуляет idle
    /// и скрыл бы долгое ожидание до него. true — пользователь на месте (или идёт плеер), проверку надо повторить;
    /// false — простой найден (засчитываем до последний ввод + IdleLimit) или окна/игры нет.
    /// </summary>
    public bool Sample(DateTime now, TimeSpan idle, bool player)
    {
        if (_cur == null || _curGame || _capEnd != null) return false;
        if (player || idle < IdleLimit) return true;
        var lastInput = now - idle;
        var end = lastInput + IdleLimit;
        _capEnd = end < _since ? _since : (end > now ? now : end);
        return false;
    }

    private void Close(DateTime now, TimeSpan idle, bool player)
    {
        if (_cur == null || _curGame) return;
        var elapsed = now - _since;
        if (elapsed <= TimeSpan.Zero) return;
        if (elapsed > MaxInterval) elapsed = MaxInterval;
        TimeSpan credited = elapsed;
        var lastInput = now - (idle < TimeSpan.Zero ? TimeSpan.Zero : idle);
        if (!player && _capEnd is { } cap)
        {
            // простой нашла проверка: до конца льготы — засчитано; после — только время после нового ввода (хвост до now от него)
            credited = cap - _since;
            if (lastInput > cap) credited += now - lastInput < IdleLimit ? now - lastInput : IdleLimit;
            if (credited > elapsed) credited = elapsed;
        }
        else if (!player)
        {
            // последний ввод был в now - idle; после него засчитываем не больше IdleLimit
            var allowed = lastInput + IdleLimit - _since;
            if (allowed < credited) credited = allowed;
        }
        if (credited <= TimeSpan.Zero) return;
        // отрезок идёт от _since на credited вперёд; через полночь делим по дням
        var from = _since;
        var left = credited;
        while (left > TimeSpan.Zero)
        {
            var midnight = from.Date.AddDays(1);
            var part = midnight - from < left ? midnight - from : left;
            _log.Add(ScreenTimeLog.DayKey(from), _cur, (long)Math.Round(part.TotalSeconds), false);
            from += part;
            left -= part;
        }
        Dirty = true;
    }
}
