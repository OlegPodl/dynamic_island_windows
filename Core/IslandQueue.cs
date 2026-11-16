using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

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

    /// <summary>
    /// «Не беспокоить»: если вернёт true, элемент ниже High отбрасывается при добавлении.
    /// Спрашивается только в момент прихода уведомления — никакого опроса в простое.
    /// </summary>
    public Func<bool>? Suppress { get; set; }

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
            if (_last != null && SameContent(_last, item)
                && (_lastInQueue || now - _lastAt < _duplicateWindow))
                return false;

            while (_items.Count >= _capacity)
            {
                // Выбрасываем самое старое из самых неважных
                int drop = 0;
                for (int i = 1; i < _items.Count; i++)
                    if (_items[i].Priority < _items[drop].Priority) drop = i;
                if (ReferenceEquals(_items[drop], _last)) _lastInQueue = false;
                _items.RemoveAt(drop);
            }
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
            int best = 0;
            for (int i = 1; i < _items.Count; i++)
                if (_items[i].Priority > _items[best].Priority) best = i;
            item = _items[best];
            _items.RemoveAt(best);
            if (ReferenceEquals(item, _last)) _lastInQueue = false;
            return true;
        }
    }

    internal static bool SameContent(IslandItem a, IslandItem b) =>
        string.Equals(a.AppName, b.AppName, StringComparison.Ordinal)
        && string.Equals(a.Title, b.Title, StringComparison.Ordinal)
        && string.Equals(a.Body, b.Body, StringComparison.Ordinal);
}
