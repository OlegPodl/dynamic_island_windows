using System;
using System.Collections.Generic;

namespace DynamicIsland.Core;

/// <summary>Кэш снимков свёрнутых окон (TV-176): не больше Max, по одному на окно, вытесняется самый старый. Чистая логика, без WinAPI.</summary>
public sealed class SnapshotCache<T> where T : class
{
    public const int Max = 16;
    private readonly List<(long Handle, T Value)> _items = new();

    public int Count => _items.Count;

    public void Put(long handle, T value)
    {
        Remove(handle);
        _items.Add((handle, value));
        if (_items.Count > Max) _items.RemoveAt(0);
        
    }

    public T? Get(long handle)
    {
        foreach (var (h, v) in _items) if (h == handle) return v;
        return null;
    }

    public void Remove(long handle) => _items.RemoveAll(x => x.Handle == handle);

    /// <summary>Убрать снимки окон, которых уже нет.</summary>
    public void Prune(Func<long, bool> alive) => _items.RemoveAll(x => !alive(x.Handle));

    public void Clear() => _items.Clear();

    /// <summary>Пустой снимок (один цвет на всех опорных точках) не храним — останется иконка.</summary>
    public static bool IsBlank(ReadOnlySpan<byte> bgra)
    {
        if (bgra.Length < 8) return true;
        int n = bgra.Length / 4, step = Math.Max(1, n / 64);
        uint first = BitConverter.ToUInt32(bgra.Slice(0, 4));
        for (int i = step; i < n; i += step)
            if (BitConverter.ToUInt32(bgra.Slice(i * 4, 4)) != first) return false;
        return true;
    }
}
