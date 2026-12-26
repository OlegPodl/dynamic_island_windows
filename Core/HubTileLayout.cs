using System;
using System.Collections.Generic;
using System.Linq;

namespace DynamicIsland.Core;

/// <summary>
/// Раскладка плиток хаба по ячейкам: 4 места на главной и 15 ячеек (5×3) на странице инструментов; плиток 17,
/// остальные ячейки инструментов пустые — плитку можно ставить с пропусками. Плеер/PiP сюда не входят.
/// Старый формат (список из 14 id по порядку) читается без потерь: первые 4 — главная, следующие 10 — первые ячейки инструментов.
/// </summary>
public sealed class HubTileLayout
{
    public const int MainSlots = 4;
    public const int ToolSlots = 13;
    public const int Total = MainSlots + ToolSlots;
    public const int ToolCells = 15, ToolColumns = 5;
    public const int CellCount = MainSlots + ToolCells;

    /// <summary>Порядок по умолчанию: главная — часы, буфер, монитор, Claude; инструменты как раньше.</summary>
    public static readonly string[] DefaultOrder =
    {
        "clock", "clip", "load", "claude",
        "pomo", "commands", "bell", "audio", "screenshot", "shelf", "picker", "screentext", "settings", "wifi", "btradio", "screen", "bt", // «bt» (нет устройства — скрыта) последней: пропуск не оставляет дыры посреди страницы
    };

    /// <summary>Плитки, появившиеся позже (TV-138): в сохранённой раскладке без них они встают в первые свободные ячейки, а не сбрасывают расстановку.</summary>
    private static readonly string[] AddedLater = { "wifi", "btradio", "screen" };

    private readonly string?[] _cells;

    public HubTileLayout() => _cells = FromOrder(DefaultOrder);

    private HubTileLayout(string?[] cells) => _cells = cells;

    private static string?[] FromOrder(IReadOnlyList<string> order)
    {
        var cells = new string?[CellCount];
        for (int i = 0; i < order.Count; i++) cells[i] = order[i]; // 14 id подряд: 4 главной + 10 первых ячеек инструментов
        return cells;
    }

    /// <summary>Из старого сохранённого списка. null, неполный, с дублями или неизвестными id — раскладка по умолчанию.</summary>
    public static HubTileLayout From(IEnumerable<string>? saved)
    {
        var list = saved?.ToArray();
        // Старый список без Wi-Fi/Bluetooth-тумблеров: новые плитки в конец инструментов
        if (list != null && list.Length == Total - AddedLater.Length && list.All(id => id != null && DefaultOrder.Contains(id) && !AddedLater.Contains(id)))
            list = list.Concat(AddedLater).ToArray();
        if (list == null || list.Length != Total) return new HubTileLayout();
        if (list.Any(id => id == null) || list.Distinct().Count() != Total) return new HubTileLayout();
        if (!list.All(id => DefaultOrder.Contains(id))) return new HubTileLayout();
        return new HubTileLayout(FromOrder(list));
    }

    /// <summary>Из сохранённых ячеек (пустая — null или ""). Неверная длина, дубли, неизвестные id, потерянная плитка — по умолчанию.</summary>
    public static HubTileLayout FromCells(IEnumerable<string?>? saved)
    {
        var list = saved?.Select(c => string.IsNullOrEmpty(c) ? null : c).ToArray();
        if (list == null || list.Length != CellCount) return new HubTileLayout();
        PlaceAddedLater(list);
        var ids = list.Where(c => c != null).Select(c => c!).ToList();
        if (ids.Count != Total || ids.Distinct().Count() != Total || !ids.All(id => DefaultOrder.Contains(id))) return new HubTileLayout();
        KeepSectionsOnMain(list);
        return new HubTileLayout(list);
    }

    /// <summary>
    /// Шапка и буфер (clock, clip) — секции главной, их нельзя унести на страницу инструментов. В сохранённых раскладках это бывало:
    /// секция оставалась на странице инструментов, на главной освобождалось место, и там оказывалось больше двух плиток (они налезали друг на друга),
    /// а «пустая» ячейка инструментов была занята секцией. Возвращаем секцию на главную: меняем её с плиткой/пустой ячейкой главной, остальное не трогаем.
    /// </summary>
    private static void KeepSectionsOnMain(string?[] cells)
    {
        foreach (var f in new[] { "clock", "clip" })
        {
            int at = Array.IndexOf(cells, f);
            if (at < MainSlots) continue; // уже на главной (или такой плитки нет — сюда не попадём: валидация ниже сбросит)
            int target = Array.FindIndex(cells, 0, MainSlots, c => c == null);
            if (target < 0) target = Array.FindIndex(cells, 0, MainSlots, c => c != "clock" && c != "clip");
            if (target < 0) continue;
            (cells[target], cells[at]) = (cells[at], cells[target]);
        }
    }

    /// <summary>Сохранение до TV-138 не знает про новые плитки: ставим их в первые пустые ячейки инструментов (если без них раскладка целая).</summary>
    private static void PlaceAddedLater(string?[] cells)
    {
        var ids = cells.Where(c => c != null).Select(c => c!).ToList();
        var missing = AddedLater.Where(a => !ids.Contains(a)).ToList();
        if (missing.Count == 0 || ids.Count != Total - missing.Count) return;
        foreach (var id in missing)
        {
            int free = Array.FindIndex(cells, MainSlots, c => c == null);
            if (free < 0) return;
            cells[free] = id;
        }
    }

    /// <summary>Все ячейки: 0..3 главная, дальше инструменты по строкам; null — пусто.</summary>
    public IReadOnlyList<string?> Cells => _cells;

    /// <summary>Плитки по порядку ячеек, без пустых (17 штук).</summary>
    public IReadOnlyList<string> Order => _cells.Where(c => c != null).Select(c => c!).ToArray();

    /// <summary>Плитки страницы по ячейкам: 0 — главная, 1 — инструменты (пустые пропущены).</summary>
    public IEnumerable<string> Page(int page) =>
        (page == 0 ? _cells.Take(MainSlots) : _cells.Skip(MainSlots)).Where(c => c != null).Select(c => c!);

    /// <summary>Ячейки страницы инструментов с пустыми (15).</summary>
    public IReadOnlyList<string?> ToolPage => _cells.Skip(MainSlots).ToArray();

    public int CellOf(string id) => Array.IndexOf(_cells, id);

    public int PageOf(string id)
    {
        int s = CellOf(id);
        return s < 0 ? -1 : s < MainSlots ? 0 : 1;
    }

    /// <summary>Поменять две плитки местами; false — одна из них неизвестна или это одна и та же плитка.</summary>
    public bool Swap(string a, string b)
    {
        int i = CellOf(a), j = CellOf(b);
        if (i < 0 || j < 0 || i == j) return false;
        (_cells[i], _cells[j]) = (_cells[j], _cells[i]);
        return true;
    }

    /// <summary>Поставить плитку в пустую ячейку страницы инструментов (индекс 0..14); false — плитка неизвестна, ячейка занята или не пуста.</summary>
    public bool MoveToTool(string id, int toolCell) => toolCell >= 0 && toolCell < ToolCells && MoveToCell(id, MainSlots + toolCell);

    /// <summary>Поставить плитку в пустую ячейку (0..3 главная, дальше инструменты); false — плитка неизвестна, ячейка занята или это её же ячейка.</summary>
    public bool MoveToCell(string id, int cell)
    {
        if (cell < 0 || cell >= CellCount) return false;
        int from = CellOf(id);
        if (from < 0 || from == cell || _cells[cell] != null) return false;
        _cells[cell] = id;
        _cells[from] = null;
        return true;
    }

    /// <summary>
    /// Ячейки страницы инструментов (0..14), которые выглядят пустыми: пустые и занятые скрытой плиткой (нет устройства/данных — её не видно).
    /// Пунктиром обводятся все такие ячейки, и в любую можно поставить плитку (в скрытой — обменом: скрытая уезжает на место удержанной).
    /// </summary>
    public IReadOnlyList<int> LooksEmptyToolCells(Func<string, bool> isHidden)
    {
        var list = new List<int>();
        for (int i = 0; i < ToolCells; i++)
        {
            var id = _cells[MainSlots + i];
            if (id == null || isHidden(id)) list.Add(i);
        }
        return list;
    }

    /// <summary>Первая пустая ячейка главной (0..3); -1 — свободных нет.</summary>
    public int FirstFreeMainCell() => Array.FindIndex(_cells, 0, MainSlots, c => c == null);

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

    public bool IsDefault => _cells.SequenceEqual(new HubTileLayout()._cells);
}
