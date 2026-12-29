using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace DynamicIsland.Core;

/// <summary>
/// TV-169: локальный счётчик использования (плитки хаба, сочетания, клики по уведомлениям) для подстройки пилюли.
/// Только целые числа по коротким ключам [a-z0-9:_.-]; никакого текста уведомлений и сети. Запись в файл раз в 10 минут
/// и при выходе — одноразовым таймером, который заводится только после первого события (в простое ничего не тикает).
/// </summary>
public sealed class UsageCounter : IDisposable
{
    public const int MaxKeys = 100, MaxKeyLength = 40;
    public static readonly TimeSpan FlushEvery = TimeSpan.FromMinutes(10);

    private readonly string _path;
    private readonly Func<bool> _enabled;
    private readonly Dictionary<string, int> _counts = new();
    private readonly object _lock = new();
    private readonly object _fileLock = new(); // один писатель файла: таймер и выход не пересекаются на .tmp
    private Timer? _timer;
    private bool _dirty;

    public UsageCounter(string path, Func<bool> enabled)
    {
        _path = path;
        _enabled = enabled;
        if (!enabled()) { DeleteFiles(); return; } // выключено правкой settings.json — старый файл не оставляем
        try { if (File.Exists(path + ".tmp")) File.Delete(path + ".tmp"); } catch { } // остаток после сбоя записи
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(path)) is { } old)
                foreach (var (k, v) in old) { var key = Clean(k); if (key != null && v > 0 && _counts.Count < MaxKeys) _counts[key] = v; }
        }
        catch (Exception ex) { Log.Write("usage load failed: " + ex.GetType().Name); }
    }

    /// <summary>Ключ только из безопасных знаков и ограниченной длины; иначе null (событие не считаем).</summary>
    public static string? Clean(string? key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        var k = key.ToLowerInvariant();
        if (k.Length > MaxKeyLength) k = k[..MaxKeyLength];
        foreach (var c in k)
            if (!(c is >= 'a' and <= 'z' || c is >= '0' and <= '9' || c is ':' or '_' or '.' or '-')) return null;
        return k;
    }

    public void Hit(string? key)
    {
        if (!_enabled()) return;
        var k = Clean(key);
        if (k == null) return;
        lock (_lock)
        {
            if (!_counts.ContainsKey(k) && _counts.Count >= MaxKeys) return;
            _counts[k] = _counts.GetValueOrDefault(k) + 1;
            _dirty = true;
            _timer ??= new Timer(_ => Flush(), null, FlushEvery, Timeout.InfiniteTimeSpan);
        }
    }

    public IReadOnlyDictionary<string, int> Snapshot()
    {
        lock (_lock) return new Dictionary<string, int>(_counts);
    }

    public void Flush()
    {
        lock (_fileLock) // весь сброс под одним замком: ни Clear, ни другой Flush не вклинятся между снимком и записью
        {
            Dictionary<string, int> copy;
            lock (_lock)
            {
                _timer?.Dispose();
                _timer = null;
                if (!_dirty) return;
                _dirty = false;
                copy = new Dictionary<string, int>(_counts);
            }
            var tmp = _path + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                File.WriteAllText(tmp, JsonSerializer.Serialize(copy.OrderBy(p => p.Key).ToDictionary(p => p.Key, p => p.Value)));
                File.Move(tmp, _path, true);
            }
            catch (Exception ex)
            {
                Log.Write("usage save failed: " + ex.GetType().Name);
                try { File.Delete(tmp); } catch { }
            }
        }
    }

    /// <summary>Выключили подсчёт: накопленное стирается и в памяти, и в файле (при выходе ничего не допишется).</summary>
    public void Clear()
    {
        lock (_fileLock)
        {
            lock (_lock)
            {
                _timer?.Dispose();
                _timer = null;
                _counts.Clear();
                _dirty = false;
            }
            DeleteFiles();
        }
    }

    private void DeleteFiles()
    {
        try { if (File.Exists(_path)) File.Delete(_path); } catch (Exception ex) { Log.Write("usage clear failed: " + ex.GetType().Name); }
        try { if (File.Exists(_path + ".tmp")) File.Delete(_path + ".tmp"); } catch { }
    }

    public void Dispose() => Flush();
}
