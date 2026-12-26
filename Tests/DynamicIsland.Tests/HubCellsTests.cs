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
        Assert.Contains("MoveToTool(_heldTile, ToolCellAt(", c);
    }

    private static string Here([System.Runtime.CompilerServices.CallerFilePath] string p = "") => p;
}
