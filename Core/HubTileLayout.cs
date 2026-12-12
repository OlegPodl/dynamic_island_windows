using System;
using System.Collections.Generic;
using System.Linq;

namespace DynamicIsland.Core;

/// <summary>
/// Раскладка плиток хаба по страницам: 4 места на главной (справа от плеера) и 10 на странице инструментов.
/// Раскладка — перестановка 14 плиток по местам; перестановка двух плиток меняет их местами. Плеер/PiP сюда не входят.
/// </summary>
public sealed class HubTileLayout
{
    public const int MainSlots = 4;
    public const int ToolSlots = 10;
    public const int Total = MainSlots + ToolSlots;

    /// <summary>Порядок по умолчанию: главная — часы, буфер, монитор, Claude; инструменты как раньше.</summary>
    public static readonly string[] DefaultOrder =
    {
        "clock", "clip", "load", "claude",
        "pomo", "commands", "bell", "audio", "bt", "screenshot", "shelf", "picker", "screentext", "settings",
    };

    private readonly string[] _order;

    public HubTileLayout() => _order = (string[])DefaultOrder.Clone();

    private HubTileLayout(string[] order) => _order = order;

    /// <summary>Из сохранённого списка. null, неполный, с дублями или неизвестными id — раскладка по умолчанию.</summary>
    public static HubTileLayout From(IEnumerable<string>? saved)
    {
        var list = saved?.ToArray();
        if (list == null || list.Length != Total) return new HubTileLayout();
        if (list.Any(id => id == null) || list.Distinct().Count() != Total) return new HubTileLayout();
        if (!list.All(id => DefaultOrder.Contains(id))) return new HubTileLayout();
        return new HubTileLayout(list);
    }

    public IReadOnlyList<string> Order => _order;

    /// <summary>Плитки страницы по местам: 0 — главная, 1 — инструменты.</summary>
    public IEnumerable<string> Page(int page) =>
        page == 0 ? _order.Take(MainSlots) : _order.Skip(MainSlots);

    public int SlotOf(string id) => Array.IndexOf(_order, id);

    public int PageOf(string id)
    {
        int s = SlotOf(id);
        return s < 0 ? -1 : s < MainSlots ? 0 : 1;
    }

    /// <summary>Поменять две плитки местами; false — одна из них неизвестна или это одна и та же плитка.</summary>
    public bool Swap(string a, string b)
    {
        int i = SlotOf(a), j = SlotOf(b);
        if (i < 0 || j < 0 || i == j) return false;
        (_order[i], _order[j]) = (_order[j], _order[i]);
        return true;
    }

    /// <summary>
    /// Ячейка главной для каждого из её мест: видимые плитки идут подряд с первой ячейки, скрытые (нет устройства) —
    /// в конец, чтобы пустая ячейка не оставалась посреди страницы.
    /// </summary>
    public static int[] MainCellsFor(IReadOnlyList<bool> visible)
    {
        var cells = new int[MainSlots];
        int next = 0;
        for (int i = 0; i < MainSlots; i++)
            if (i < visible.Count && visible[i]) cells[i] = next++;
        for (int i = 0; i < MainSlots; i++)
            if (!(i < visible.Count && visible[i])) cells[i] = next++;
        return cells;
    }

    public bool IsDefault => _order.SequenceEqual(DefaultOrder);
}
