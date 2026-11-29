using System;
using System.Collections.Generic;
using System.IO;

namespace DynamicIsland.Core;

/// <summary>
/// TV-66: полка файлов. Храним только пути (файлы не копируем и не читаем), в памяти, на время работы пилюли.
/// Новые сверху, без повторов, не больше <see cref="Max"/>; исчезнувшие с диска убираются <see cref="Prune"/>.
/// </summary>
public sealed class FileShelf
{
    public const int Max = 6;

    private readonly List<string> _items = new();
    private readonly Func<string, bool> _exists;

    private readonly Func<string, DriveType> _driveType;

    public FileShelf(Func<string, bool>? exists = null, Func<string, DriveType>? driveType = null)
    {
        _exists = exists ?? PathExists;
        _driveType = driveType ?? (root => new DriveInfo(root).DriveType);
    }

    public IReadOnlyList<string> Items => _items;

    public static bool PathExists(string path) => File.Exists(path) || Directory.Exists(path);

    /// <summary>Кладёт пути на полку; возвращает, сколько легло. Пустые, относительные, сетевые и несуществующие пропускаем.</summary>
    public int Add(IEnumerable<string>? paths)
    {
        if (paths == null) return 0;
        int added = 0;
        foreach (var raw in paths)
        {
            var path = Normalize(raw);
            // Сетевые пути не берём: проверка существования в UI-потоке при недоступной сети висит на таймауте SMB
            if (path == null || IsNetworkPath(path, _driveType) || !_exists(path)) continue;
            int i = IndexOf(path);
            if (i >= 0) _items.RemoveAt(i); // повтор поднимаем наверх
            _items.Insert(0, path);
            added++;
        }
        if (_items.Count > Max) _items.RemoveRange(Max, _items.Count - Max);
        return added;
    }

    public bool Remove(string path)
    {
        int i = IndexOf(path);
        if (i < 0) return false;
        _items.RemoveAt(i);
        return true;
    }

    public void Clear() => _items.Clear();

    /// <summary>Убирает с полки пути, которых больше нет на диске; возвращает, сколько убрано.</summary>
    public int Prune()
    {
        return _items.RemoveAll(p => !_exists(p));
    }

    /// <summary>UNC (\\сервер\шара, \\?\UNC\…) или буква сетевого диска. Не смогли определить — считаем сетевым.</summary>
    public static bool IsNetworkPath(string path, Func<string, DriveType> driveType)
    {
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal)) return true;
        try
        {
            var root = Path.GetPathRoot(path);
            return string.IsNullOrEmpty(root) || driveType(root) == DriveType.Network;
        }
        catch (Exception) { return true; }
    }

    /// <summary>Имя для строки: файл или папка; у корня диска — сам путь.</summary>
    public static string DisplayName(string path)
    {
        var name = Path.GetFileName(path.TrimEnd('\\', '/'));
        return string.IsNullOrEmpty(name) ? path : name;
    }

    /// <summary>«Полка», «Полка · 3».</summary>
    public static string TileText(int n) => n <= 0 ? "Полка" : $"Полка · {n}";

    private int IndexOf(string path) =>
        _items.FindIndex(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));

    private static string? Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        try
        {
            if (!Path.IsPathFullyQualified(raw)) return null;
            return Path.GetFullPath(raw);
        }
        catch (Exception) { return null; }
    }
}
