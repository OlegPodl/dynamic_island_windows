using System;
using System.Collections.Generic;

namespace DynamicIsland.Core;

/// <summary>Одна запись истории буфера обмена: только текст, только в памяти.</summary>
public sealed record ClipEntry(long Id, string Text, DateTimeOffset Time)
{
    /// <summary>Одна строка для списка в пилюле.</summary>
    public string Preview => ClipboardHistory.Preview(Text);
}

/// <summary>
/// Последние N скопированных текстов (TV-41). Чистая логика без Win32 — покрыто тестами.
/// Хранится ТОЛЬКО в памяти: на диск, в журнал и в сеть содержимое не попадает.
/// Не потокобезопасна: звать из UI-потока.
/// </summary>
public sealed class ClipboardHistory
{
    public const int DefaultSize = 10, MaxSize = 50, MaxTextLength = 10_000;
    private readonly List<ClipEntry> _items = new();
    private long _nextId;

    public int Size { get; private set; }

    public ClipboardHistory(int size = DefaultSize) => Size = Math.Clamp(size, 1, MaxSize);

    /// <summary>Новые сверху.</summary>
    public IReadOnlyList<ClipEntry> Items => _items;

    /// <summary>Изменить вместимость; лишнее старое отбрасывается.</summary>
    public void Resize(int size)
    {
        Size = Math.Clamp(size, 1, MaxSize);
        Trim();
    }

    /// <summary>Добавить текст. Пустой и из одних пробелов игнорируется; одинаковый с уже лежащим поднимается наверх.
    /// Слишком длинный обрезается. true — список изменился.</summary>
    public bool Add(string? text, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (text.Length > MaxTextLength) text = text[..MaxTextLength];
        if (_items.Count > 0 && _items[0].Text == text) return false; // тот же текст уже наверху
        _items.RemoveAll(e => e.Text == text);
        _items.Insert(0, new ClipEntry(++_nextId, text, now));
        Trim();
        return true;
    }

    public ClipEntry? Find(long id) => _items.Find(e => e.Id == id);

    public bool Remove(long id) => _items.RemoveAll(e => e.Id == id) > 0;

    public void Clear() => _items.Clear();

    private void Trim()
    {
        if (_items.Count > Size) _items.RemoveRange(Size, _items.Count - Size);
    }

    /// <summary>Текст в одну строку: переводы строк и табы → пробел, лишние пробелы схлопнуты, длина ограничена многоточием.</summary>
    public static string Preview(string text, int max = 80)
    {
        var sb = new System.Text.StringBuilder(Math.Min(text.Length, max + 1));
        bool space = true; // не начинаем с пробела
        foreach (var ch in text)
        {
            if (char.IsWhiteSpace(ch) || char.IsControl(ch)) { if (!space) { sb.Append(' '); space = true; } }
            else { sb.Append(ch); space = false; }
            if (sb.Length > max) break;
        }
        var s = sb.ToString().TrimEnd();
        return s.Length > max ? s[..(max - 1)] + "…" : s;
    }

    /// <summary>Форматы-«метки», наличие любого из которых значит «не запоминать эту копию»: стандартная метка Windows
    /// и метка KeePass и других менеджеров паролей.</summary>
    public static readonly string[] ExcludeFormatNames =
    {
        "ExcludeClipboardContentFromMonitorProcessing",
        "Clipboard Viewer Ignore",
    };

    /// <summary>Текст из блока памяти CF_UNICODETEXT. Блок может прийти от любой программы и быть без завершающего нуля,
    /// поэтому длину берём из размера блока, а не ищем нуль в чужой памяти; обрезаем по первому нулю внутри блока.</summary>
    public static string TextFromBlock(ReadOnlySpan<char> block)
    {
        int z = block.IndexOf('\0');
        return (z >= 0 ? block[..z] : block).ToString();
    }

    /// <summary>
    /// Можно ли запоминать содержимое. Менеджеры паролей и банки помечают копию форматами
    /// ExcludeClipboardContentFromMonitorProcessing (наличие формата) и CanIncludeInClipboardHistory (DWORD 0 = нельзя).
    /// canIncludeInHistory: null — формата нет.
    /// </summary>
    public static bool ShouldCapture(bool hasExcludeFromMonitor, int? canIncludeInHistory) =>
        !hasExcludeFromMonitor && canIncludeInHistory != 0;
}
