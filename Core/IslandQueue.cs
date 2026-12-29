using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

namespace DynamicIsland.Core;

/// <summary>
/// Потокобезопасная очередь событий. Писать можно из любого потока.
/// Ограничена по размеру (старые события выбрасываются) и не принимает подряд точный дубль
/// (тот же AppName + Title + Body), чтобы поток одинаковых уведомлений не крутил пилюлю бесконечно.
/// </summary>
public sealed class IslandQueue
{
    public const int DefaultCapacity = 20;

    /// <summary>Дубль, пришедший вскоре после того, как предыдущий уже забрали на показ, тоже отбрасывается.</summary>
    public static readonly TimeSpan DefaultDuplicateWindow = TimeSpan.FromSeconds(5);

    private readonly List<IslandItem> _items = new();
    private readonly object _lock = new();
    private readonly int _capacity;
    private readonly TimeSpan _duplicateWindow;
    private readonly Func<DateTime> _now;
    private IslandItem? _last;
    private DateTime _lastAt;
    private bool _lastInQueue;
    private const int RememberedSources = 64;
    private readonly Queue<uint> _sources = new();

    /// <summary>
    /// «Не беспокоить»: если вернёт true, элемент ниже High отбрасывается при добавлении.
    /// Спрашивается только в момент прихода уведомления — никакого опроса в простое.
    /// </summary>
    public Func<bool>? Suppress { get; set; }

    /// <summary>
    /// Окно склейки повторов (<see cref=IslandItem.MergeKey/>): ещё не показанные события одного отправителя за это время
    /// сливаются в одно с растущим Repeat. null или 0 — не склеивать. Спрашивается только в момент прихода.
    /// </summary>
    public Func<TimeSpan>? MergeWindow { get; set; }

    /// <summary>
    /// TV-169: «тихий чат». После показа уведомления с этим ключом (приложение+чат) следующие от него (ниже High) ждут в очереди
    /// столько времени и показываются одной строкой «×N» с последним текстом. null или 0 — выключено.
    /// </summary>
    public Func<TimeSpan>? ChatCooldown { get; set; }

    private readonly Dictionary<string, DateTime> _shownKeys = new();

    /// <summary>Вызывается в потоке того, кто добавил элемент.</summary>
    public event Action? ItemAdded;

    public IslandQueue() : this(DefaultCapacity, DefaultDuplicateWindow, null) { }

    internal IslandQueue(int capacity, TimeSpan duplicateWindow, Func<DateTime>? now)
    {
        if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
        _capacity = capacity;
        _duplicateWindow = duplicateWindow;
        _now = now ?? (() => DateTime.UtcNow);
    }

    public int Count
    {
        get { lock (_lock) return _items.Count; }
    }

    /// <summary>false — элемент отброшен как дубль предыдущего.</summary>
    public bool Enqueue(IslandItem item)
    {
        lock (_lock)
        {
            if (item.Priority < IslandPriority.High && Suppress?.Invoke() == true)
                return false;
            var now = _now();
            if (item.SourceId is uint source && _sources.Contains(source))
                return false; // то же самое уведомление пришло повторно — это не повтор
            if (TryMerge(item, now))
            {
                RememberSource(item);
                return true;
            }
            int repeat = item.Repeat;
            var since = now;
            if (_last != null && SameContent(_last, item))
            {
                // Новое уведомление с тем же текстом при включённой склейке не дубль: первое уже на экране,
                // следующее встаёт в очередь и несёт общий счёт «×N»
                var window = CountsRepeats(item) ? MergeWindow?.Invoke() ?? TimeSpan.Zero : TimeSpan.Zero;
                if (window > TimeSpan.Zero)
                {
                    if (now - _last.QueuedAt < window)
                    {
                        repeat += _last.Repeat;
                        since = _last.QueuedAt; // окно по-прежнему считается от первого в серии
                    }
                }
                else if (_lastInQueue || now - _lastAt < _duplicateWindow)
                    return false;
            }
            if (repeat != item.Repeat) item = item.WithRepeat(repeat);

            while (_items.Count >= _capacity)
            {
                // Выбрасываем самое старое из самых неважных
                int drop = 0;
                for (int i = 1; i < _items.Count; i++)
                    if (_items[i].Priority < _items[drop].Priority) drop = i;
                if (ReferenceEquals(_items[drop], _last)) _lastInQueue = false;
                _items.RemoveAt(drop);
            }
            item.QueuedAt = since;
            RememberSource(item);
            _items.Add(item);
            _last = item;
            _lastAt = now;
            _lastInQueue = true;
        }
        ItemAdded?.Invoke();
        return true;
    }

    public bool TryDequeue([NotNullWhen(true)] out IslandItem? item)
    {
        lock (_lock)
        {
            item = null;
            if (_items.Count == 0) return false;
            // Первый из самых важных: внутри одной важности порядок прихода сохраняется
            var now = _now();
            int best = -1;
            for (int i = 0; i < _items.Count; i++)
            {
                if (IsHeld(_items[i], now)) continue; // чат ещё «тихий»: ждёт конца паузы
                if (best < 0 || _items[i].Priority > _items[best].Priority) best = i;
            }
            if (best < 0) return false;
            item = _items[best];
            _items.RemoveAt(best);
            if (ReferenceEquals(item, _last)) _lastInQueue = false;
            RememberShown(item, now);
            return true;
        }
    }

    /// <summary>Через сколько освободится ближайший ждущий элемент; null — ждущих нет (для одноразового таймера показа).</summary>
    public TimeSpan? HoldRemaining()
    {
        lock (_lock)
        {
            var cd = ChatCooldown?.Invoke() ?? TimeSpan.Zero;
            if (cd <= TimeSpan.Zero) return null;
            var now = _now();
            TimeSpan? min = null;
            foreach (var it in _items)
            {
                if (it.MergeKey == null || it.Priority >= IslandPriority.High || !_shownKeys.TryGetValue(it.MergeKey, out var at)) continue;
                var left = cd - (now - at);
                if (left > TimeSpan.Zero && (min == null || left < min)) min = left;
            }
            return min;
        }
    }

    private bool IsHeld(IslandItem it, DateTime now)
    {
        if (it.MergeKey == null || it.Priority >= IslandPriority.High) return false;
        var cd = ChatCooldown?.Invoke() ?? TimeSpan.Zero;
        return cd > TimeSpan.Zero && _shownKeys.TryGetValue(it.MergeKey, out var at) && now - at < cd;
    }

    private void RememberShown(IslandItem it, DateTime now)
    {
        if (it.MergeKey == null || it.Priority >= IslandPriority.High) return;
        var cd = ChatCooldown?.Invoke() ?? TimeSpan.Zero;
        if (cd <= TimeSpan.Zero) { _shownKeys.Clear(); return; }
        _shownKeys[it.MergeKey] = now;
        if (_shownKeys.Count > 64)
            foreach (var k in _shownKeys.Where(p => now - p.Value >= cd).Select(p => p.Key).ToList()) _shownKeys.Remove(k);
    }

    private static bool CountsRepeats(IslandItem item) =>
        item.SourceId != null && item.MergeKey != null && item.Priority < IslandPriority.High;

    private void RememberSource(IslandItem item)
    {
        if (item.SourceId is not uint id) return;
        _sources.Enqueue(id);
        if (_sources.Count > RememberedSources) _sources.Dequeue();
    }

    /// <summary>Склеить с ещё не показанным событием того же отправителя (кроме High). Вызывается под замком.</summary>
    private bool TryMerge(IslandItem item, DateTime now)
    {
        if (item.MergeKey == null || item.Priority >= IslandPriority.High) return false;
        var window = MergeWindow?.Invoke() ?? TimeSpan.Zero;
        if (window <= TimeSpan.Zero) return false;
        for (int i = 0; i < _items.Count; i++)
        {
            var old = _items[i];
            if (old.MergeKey != item.MergeKey || old.Priority >= IslandPriority.High) continue;
            if (now - old.QueuedAt >= window && !IsHeld(old, now)) continue; // ждущий «тихого чата» собирает всё, что пришло за паузу
            var merged = item.WithRepeat(old.Repeat + Math.Max(1, item.Repeat));
            merged.QueuedAt = old.QueuedAt; // окно считается от первого в серии
            _items[i] = merged;
            if (ReferenceEquals(old, _last)) _last = merged;
            return true;
        }
        return false;
    }

    internal static bool SameContent(IslandItem a, IslandItem b) =>
        string.Equals(a.AppName, b.AppName, StringComparison.Ordinal)
        && string.Equals(a.Title, b.Title, StringComparison.Ordinal)
        && string.Equals(a.Body, b.Body, StringComparison.Ordinal);
}
