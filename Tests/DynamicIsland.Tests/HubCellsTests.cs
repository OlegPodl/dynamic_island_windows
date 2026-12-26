using System.Linq;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class HubCellsTests
{
    [Fact]
    public void Default_FirstThirteenToolCellsFilled_LastTwoEmpty()
    {
        var l = new HubTileLayout();
        Assert.Equal(HubTileLayout.CellCount, l.Cells.Count);
        Assert.Equal(HubTileLayout.ToolCells, l.ToolPage.Count);
        Assert.Equal("pomo", l.ToolPage[0]);
        Assert.Equal("bt", l.ToolPage[12]);
        Assert.All(l.ToolPage.Skip(13), c => Assert.Null(c));
        Assert.True(l.IsDefault);
    }

    [Fact]
    public void LegacyOrder_MigratesWithoutLoss()
    {
        var legacy = HubTileLayout.DefaultOrder.Reverse().ToArray();
        var l = HubTileLayout.From(legacy);
        Assert.Equal(legacy, l.Order);                       // тот же порядок
        Assert.Equal(legacy.Take(4), l.Page(0));             // главная — первые 4
        Assert.Equal(legacy.Skip(4), l.ToolPage.Take(13));   // инструменты — первые 13 ячеек
        Assert.All(l.ToolPage.Skip(13), c => Assert.Null(c));
    }

    [Fact]
    public void MoveToTool_IntoEmptyCell_LeavesHoleBehind()
    {
        var l = new HubTileLayout();
        Assert.True(l.MoveToTool("pomo", 14));
        Assert.Null(l.ToolPage[0]);
        Assert.Equal("pomo", l.ToolPage[14]);
        Assert.False(l.IsDefault);
        Assert.Equal(HubTileLayout.Total, l.Order.Count);
    }

    [Fact]
    public void MoveToTool_FromMainPage_Works()
    {
        var l = new HubTileLayout();
        Assert.True(l.MoveToTool("load", 14));
        Assert.Equal(1, l.PageOf("load"));
        Assert.Null(l.Cells[2]);
        Assert.Equal(new[] { "clock", "clip", "claude" }, l.Page(0));
    }

    [Theory]
    [InlineData("pomo", 1)]    // занята
    [InlineData("pomo", 0)]    // та же ячейка
    [InlineData("pomo", -1)]
    [InlineData("pomo", 15)]
    [InlineData("nope", 12)]
    public void MoveToTool_Rejected_ChangesNothing(string id, int cell)
    {
        var l = new HubTileLayout();
        Assert.False(l.MoveToTool(id, cell));
        Assert.True(l.IsDefault);
    }

    [Fact]
    public void Swap_KeepsHoles()
    {
        var l = new HubTileLayout();
        l.MoveToTool("pomo", 14);
        Assert.True(l.Swap("commands", "pomo"));
        Assert.Equal("pomo", l.ToolPage[1]);
        Assert.Equal("commands", l.ToolPage[14]);
        Assert.Null(l.ToolPage[0]);
    }

    [Fact]
    public void FromCells_RoundTrip_WithEmptyAsNullOrBlank()
    {
        var l = new HubTileLayout();
        l.MoveToTool("settings", 14); l.MoveToTool("pomo", 11);
        var saved = l.Cells.Select(c => c ?? "").ToArray();
        var back = HubTileLayout.FromCells(saved);
        Assert.Equal(l.Cells, back.Cells);
        Assert.Equal(l.Cells, HubTileLayout.FromCells(l.Cells).Cells);
    }

    [Theory]
    [InlineData(0)] // null
    [InlineData(1)] // короткий
    [InlineData(2)] // дубль
    [InlineData(3)] // неизвестный id
    [InlineData(4)] // потерянная плитка
    public void FromCells_Invalid_FallsBackToDefault(int bad)
    {
        var good = new HubTileLayout().Cells.ToArray();
        string?[]? saved = bad switch
        {
            0 => null,
            1 => good.Take(5).ToArray(),
            2 => good.Select((c, i) => i == 1 ? "clock" : c).ToArray(),
            3 => good.Select((c, i) => i == 0 ? "ghost" : c).ToArray(),
            _ => good.Select((c, i) => i == 0 ? null : c).ToArray(),
        };
        Assert.True(HubTileLayout.FromCells(saved).IsDefault);
    }

    [Fact]
    public void Settings_NewFormatRoundTrip_AndOldFileStillReads()
    {
        var l = new HubTileLayout();
        l.MoveToTool("bt", 13);
        var s = new AppSettings { HubTileCells = l.Cells.Select(c => c ?? "").ToArray() };
        var back = AppSettings.FromJson(s.ToJson());
        Assert.Equal(l.Cells, HubTileLayout.FromCells(back.HubTileCells).Cells);

        var old = AppSettings.FromJson("{ \"HubTileOrder\": " + System.Text.Json.JsonSerializer.Serialize(HubTileLayout.DefaultOrder.Reverse().ToArray()) + " }");
        Assert.Null(old.HubTileCells);
        Assert.Equal(HubTileLayout.DefaultOrder.Reverse(), HubTileLayout.From(old.HubTileOrder).Order);
    }

    [Fact]
    public void Ui_SavesCells_LoadsCellsFirst_ThenLegacy()
    {
        var here = System.IO.Path.GetDirectoryName(Here())!;
        var c = System.IO.File.ReadAllText(System.IO.Path.GetFullPath(System.IO.Path.Combine(here, "..", "..", "UI", "IslandWindow.HubEdit.cs")));
        Assert.Contains("s.HubTileCells != null ? HubTileLayout.FromCells(s.HubTileCells) : HubTileLayout.From(s.HubTileOrder)", c);
        Assert.Contains("_settings.HubTileCells = _tileLayout.IsDefault ? null", c);
        Assert.Contains("_tileLayout.MoveToTool(held, cell)", c);
        Assert.Contains("int cell = ToolCellAt(p);", c);
        Assert.Contains("TryPutOnEmpty(_heldTile, sender,", c);
    }

    // TV-153: пустые места принимают плитку на любой странице
    [Fact]
    public void MoveToCell_MainEmptyCell_FromTools_AndBack()
    {
        var l = new HubTileLayout();
        Assert.Equal(-1, l.FirstFreeMainCell());
        Assert.True(l.MoveToTool("load", 14));                 // главная освободила ячейку
        int free = l.FirstFreeMainCell();
        Assert.Equal(2, free);                                 // load стояла в ячейке 2 (часы, буфер, load, claude)
        Assert.True(l.MoveToCell("pomo", free));               // инструмент -> главная
        Assert.Equal(0, l.PageOf("pomo"));
        Assert.Null(l.Cells[HubTileLayout.MainSlots + 0]);     // его старая ячейка инструментов пуста
        Assert.True(l.MoveToCell("pomo", HubTileLayout.MainSlots + 0)); // и обратно
        Assert.Equal(1, l.PageOf("pomo"));
        Assert.Equal(Total(l), 17);                            // плитки не потерялись
    }

    private static int Total(HubTileLayout l) => l.Order.Count;

    [Theory]
    [InlineData("pomo", 4)]    // занятая ячейка (commands)
    [InlineData("pomo", 99)]   // вне сетки
    [InlineData("pomo", -1)]
    [InlineData("nope", 15)]   // неизвестная плитка
    public void MoveToCell_Rejected_ChangesNothing(string id, int cell)
    {
        var l = new HubTileLayout();
        var before = l.Cells.ToArray();
        Assert.False(l.MoveToCell(id, cell));
        Assert.Equal(before, l.Cells.ToArray());
    }

    [Fact]
    public void Ui_ShowsEmptyPlacesOnBothPages_AlwaysInEdit_HintNotTruncated()
    {
        var here = System.IO.Path.GetDirectoryName(Here())!;
        string Read(string f) => System.IO.File.ReadAllText(System.IO.Path.GetFullPath(System.IO.Path.Combine(here, "..", "..", "UI", f))).Replace("\r\n", "\n");
        var c = Read("IslandWindow.HubEdit.cs");
        Assert.Contains("EmptyMainPlaces()", c);
        Assert.DoesNotContain("_heldTile != null && HubToolsPage.ActualWidth", c);   // пунктир больше не только при удержанной плитке
        Assert.Contains("_hubPager.Page == 0 && HubMainPage.ActualWidth > 0", c);
        Assert.Contains("_tileLayout.FirstFreeMainCell()", c);
        var x = Read("IslandWindow.xaml");
        Assert.Contains("TextWrapping=\"Wrap\" LineHeight=\"14\"", x); // подсказка переносится на вторую строку, не налезает на точки страниц
        Assert.Contains("MaxWidth=\"200\"", x);
        Assert.Contains("Тапните плитку, затем другую плитку или пустое место", x);
    }

    [Fact]
    public void LooksEmptyToolCells_CountsNullAndHiddenTiles()
    {
        var l = new HubTileLayout();   // инструменты: 13 плиток в ячейках 0..12, 13 и 14 пусты
        Assert.Equal(new[] { 13, 14 }, l.LooksEmptyToolCells(_ => false).ToArray());
        // скрытые плитки (нет устройства) тоже выглядят пустыми и должны обводиться
        var hidden = new[] { "bt", "bell" };
        var got = l.LooksEmptyToolCells(id => hidden.Contains(id)).ToArray();
        Assert.Equal(new[] { 2, 12, 13, 14 }.OrderBy(x => x), got.OrderBy(x => x));   // bell = ячейка 2, bt = ячейка 12
        Assert.Empty(new HubTileLayout().LooksEmptyToolCells(_ => false).Except(new[] { 13, 14 }));
    }

    [Fact]
    public void Ui_DrawsEveryLookEmptyToolCell_AndSwapsWithHidden()
    {
        var here = System.IO.Path.GetDirectoryName(Here())!;
        var c = System.IO.File.ReadAllText(System.IO.Path.GetFullPath(System.IO.Path.Combine(here, "..", "..", "UI", "IslandWindow.HubEdit.cs"))).Replace("\r\n", "\n");
        Assert.Contains("_tileLayout.LooksEmptyToolCells(IsTileHidden)", c);
        Assert.Contains("at != held && IsTileHidden(at) && _tileLayout.Swap(held, at)", c);
        Assert.DoesNotContain("if (cells[i] != null) continue;", c);
        // пунктир пустого места такой же заметный, как у плиток, независимо от удержанной плитки
        var slot = c[c.IndexOf("private void AddEmptySlot")..];
        Assert.Contains("Color.FromArgb(190, c.R, c.G, c.B)", slot);
        Assert.Contains("new DoubleCollection { 4, 3 }", slot);
        Assert.DoesNotContain("(byte)110", c);
        // после каждого переноса/обмена/выбора — пересборка пунктира сразу и ещё раз после раскладки (ContextIdle)
        var up = c[c.IndexOf("private void HubEditPreviewUp")..c.IndexOf("private bool TryPutOnEmpty")];
        Assert.Contains("RefreshHubEditAfterMove();", up);
        Assert.DoesNotContain("RefreshHubEdit();", up);
        Assert.Contains("DispatcherPriority.ContextIdle", c);
    }

    private static string Here([System.Runtime.CompilerServices.CallerFilePath] string p = "") => p;
}
