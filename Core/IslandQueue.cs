using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace DynamicIsland.Core;

/// <summary>Потокобезопасная очередь событий. Писать можно из любого потока.</summary>
public sealed class IslandQueue
{
    private readonly Queue<IslandItem> _items = new();
    private readonly object _lock = new();

    /// <summary>Вызывается в потоке того, кто добавил элемент.</summary>
    public event Action? ItemAdded;

    public void Enqueue(IslandItem item)
    {
        lock (_lock)
            _items.Enqueue(item);
        ItemAdded?.Invoke();
    }

    public bool TryDequeue([NotNullWhen(true)] out IslandItem? item)
    {
        lock (_lock)
            return _items.TryDequeue(out item);
    }
}
