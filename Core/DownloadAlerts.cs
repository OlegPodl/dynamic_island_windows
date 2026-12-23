using System;
using System.Collections.Generic;
using System.IO;

namespace DynamicIsland.Core;

/// <summary>
/// «Загрузка завершена»: чистая логика без Win32. Содержимое файлов не читаем — только имя и размер.
/// Браузеры качают во временный файл (.crdownload, .part…) и переименовывают в итоговый: считаем завершением именно
/// переименование временного имени в итоговое, либо новый файл с итоговым именем, размер которого перестал расти.
/// </summary>
public sealed class DownloadGate
{
    /// <summary>Через сколько проверяем, что новый файл с итоговым именем перестал расти.</summary>
    public static readonly TimeSpan SettleDelay = TimeSpan.FromSeconds(3);
    /// <summary>Одно имя не чаще раза в это время (Created+Renamed+Changed на один файл).</summary>
    public static readonly TimeSpan SameNameGap = TimeSpan.FromSeconds(15);

    private static readonly string[] TempExt =
        { ".crdownload", ".part", ".partial", ".tmp", ".temp", ".download", ".opdownload", ".!ut", ".aria2", ".filepart" };

    private readonly object _gate = new();
    private readonly Dictionary<string, DateTime> _seen = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Временное/служебное имя: частичная загрузка, скрытый или системный файл.</summary>
    public static bool IsTemp(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return true;
        var name = Path.GetFileName(fileName);
        if (name.Length == 0 || name.StartsWith('.') || name.StartsWith('~')) return true;
        if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) || name.Equals("thumbs.db", StringComparison.OrdinalIgnoreCase)) return true;
        return Array.IndexOf(TempExt, Path.GetExtension(name).ToLowerInvariant()) >= 0;
    }

    /// <summary>Переименование файла = завершение загрузки: было временное имя, стало итоговое.</summary>
    public static bool IsCompletionRename(string? oldName, string? newName) => IsTemp(oldName) && !IsTemp(newName);

    /// <summary>Файл перестал расти: размер не изменился с прошлого замера и не нулевой.</summary>
    public static bool IsSettled(long sizeBefore, long sizeNow) => sizeNow > 0 && sizeNow == sizeBefore;

    internal int Tracked { get { lock (_gate) return _seen.Count; } }

    /// <summary>Показывать ли это имя сейчас (повторы одного имени гасятся). Память ограничена.</summary>
    public bool Accept(string name, DateTime now)
    {
        lock (_gate)
        {
            if (_seen.Count >= 64)
            {
                var stale = new List<string>();
                foreach (var kv in _seen) if (now - kv.Value >= SameNameGap) stale.Add(kv.Key);
                foreach (var k in stale) _seen.Remove(k);
                if (_seen.Count >= 64) _seen.Clear();
            }
            if (_seen.TryGetValue(name, out var t) && now >= t && now - t < SameNameGap) return false;
            _seen[name] = now;
            return true;
        }
    }

    public static (string Title, string Body, string Glyph) Text(string fileName) =>
        ("Загрузка завершена", SafeText.Clean(Path.GetFileName(fileName), 260), "");
}
