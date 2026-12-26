using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv140Tests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Src(string dir, string file) =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", dir, file))).Replace("\r\n", "\n");

    // Раскладка владельца на b3a1668 (из его settings.json): буфер «clip» оказался на странице инструментов, на главной — дыры
    private static readonly string[] Owner =
        { "clock", "", "load", "", "commands", "clip", "screentext", "claude", "bt", "screenshot", "shelf", "picker", "pomo", "settings", "wifi", "btradio", "bell", "", "audio" };

    private static bool Fixed(string? id) => id is "clock" or "clip";

    [Fact]
    public void OwnerLayout_SectionsBackOnMain_AtMostTwoTilesThere()
    {
        var l = HubTileLayout.FromCells(Owner);
        Assert.Equal(0, l.PageOf("clock"));
        Assert.Equal(0, l.PageOf("clip"));
        Assert.True(l.Cells.Take(HubTileLayout.MainSlots).Count(c => c != null && !Fixed(c)) <= 2);
        Assert.Equal(HubTileLayout.Total, l.Order.Distinct().Count());                         // ничего не потеряно и не задвоено
        Assert.Equal("load", l.Cells[2]);                                     // плитка владельца осталась на месте
        Assert.Null(l.ToolPage[1]);                                           // «пустая» ячейка №2 теперь действительно пустая
        Assert.Equal("commands", l.ToolPage[0]);
        Assert.Equal("screentext", l.ToolPage[2]);
    }

    [Fact]
    public void ThreeTilesOnMainWithSectionOnTools_IsRepaired()
    {
        // главная: часы, колокольчик, нагрузка, звук; буфер ушёл на инструменты — раньше три плитки налезали на главной
        var cells = new string?[HubTileLayout.CellCount];
        string[] head = { "clock", "bell", "load", "audio" };
        for (int i = 0; i < 4; i++) cells[i] = head[i];
        string[] tools = { "clip", "commands", "claude", "pomo", "screenshot", "shelf", "picker", "screentext", "settings", "wifi", "btradio", "bt" };
        for (int i = 0; i < tools.Length; i++) cells[4 + i] = tools[i];
        var l = HubTileLayout.FromCells(cells);
        Assert.Equal(0, l.PageOf("clip"));
        Assert.True(l.Cells.Take(4).Count(c => c != null && !Fixed(c)) <= 2);
        Assert.Equal(HubTileLayout.Total, l.Order.Distinct().Count());
    }

    [Fact]
    public void HealthyLayout_IsLeftAlone()
    {
        var l = new HubTileLayout();
        l.MoveToTool("load", 14);
        var back = HubTileLayout.FromCells(l.Cells);
        Assert.Equal(l.Cells, back.Cells);
        Assert.True(HubTileLayout.FromCells(new HubTileLayout().Cells).IsDefault);
    }

    [Fact]
    public void ToolTiles_GetSingleColumn_AfterComingFromMain()
    {
        var s = Src("UI", "IslandWindow.HubEdit.cs");
        Assert.Contains("Grid.SetColumnSpan(el, 1);", s);
        Assert.Contains("Grid.SetColumnSpan(els[i], 2);", s);   // на главной по-прежнему две колонки
    }
}
