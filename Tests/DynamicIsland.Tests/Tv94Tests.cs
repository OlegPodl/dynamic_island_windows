using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>Расстановка плиток хаба: раскладка из 14 мест, обмен плиток, сохранение, режим правки.</summary>
public class Tv94Tests
{
    private static string Src(string a, string b, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", a, b));

    [Fact]
    public void Default_IsFourOnMain_TenOnTools_AsBefore()
    {
        var l = new HubTileLayout();
        Assert.Equal(new[] { "clock", "clip", "load", "claude" }, l.Page(0));
        Assert.Equal(10, l.Page(1).Count());
        Assert.Equal("pomo", l.Page(1).First());
        Assert.Equal("settings", l.Page(1).Last());
        Assert.True(l.IsDefault);
        Assert.Equal(HubTileLayout.Total, l.Order.Distinct().Count());
    }

    [Fact]
    public void Swap_ExchangesTilesAcrossPages()
    {
        var l = new HubTileLayout();
        Assert.True(l.Swap("clock", "pomo"));
        Assert.Equal(1, l.PageOf("clock"));
        Assert.Equal(0, l.PageOf("pomo"));
        Assert.Equal("pomo", l.Order[0]);
        Assert.Equal("clock", l.Order[4]);
        Assert.False(l.IsDefault);
        Assert.Equal(HubTileLayout.Total, l.Order.Distinct().Count());
    }

    [Fact]
    public void Swap_SameOrUnknown_ChangesNothing()
    {
        var l = new HubTileLayout();
        Assert.False(l.Swap("clock", "clock"));
        Assert.False(l.Swap("clock", "nope"));
        Assert.False(l.Swap("nope", "clock"));
        Assert.True(l.IsDefault);
    }

    [Fact]
    public void From_ValidList_IsKept()
    {
        var order = HubTileLayout.DefaultOrder.Reverse().ToArray();
        Assert.Equal(order, HubTileLayout.From(order).Order);
    }

    [Theory]
    [InlineData(0)] // null
    [InlineData(1)] // короткий
    [InlineData(2)] // с дублем
    [InlineData(3)] // с неизвестным id
    [InlineData(4)] // с null внутри
    public void From_Broken_FallsBackToDefault(int kind)
    {
        string[]? saved = kind switch
        {
            0 => null,
            1 => HubTileLayout.DefaultOrder.Take(5).ToArray(),
            2 => HubTileLayout.DefaultOrder.Select((x, i) => i == 1 ? "clock" : x).ToArray(),
            3 => HubTileLayout.DefaultOrder.Select((x, i) => i == 0 ? "ghost" : x).ToArray(),
            _ => HubTileLayout.DefaultOrder.Select((x, i) => i == 0 ? null! : x).ToArray(),
        };
        Assert.True(HubTileLayout.From(saved).IsDefault);
    }

    [Fact]
    public void From_DoesNotShareArrayWithCaller()
    {
        var order = HubTileLayout.DefaultOrder.ToArray();
        var l = HubTileLayout.From(order);
        l.Swap("clock", "clip");
        Assert.Equal("clock", order[0]);
    }

    [Fact]
    public void Settings_RoundTripAndOldFile()
    {
        var s = new AppSettings();
        Assert.Null(s.HubTileOrder);
        var l = new HubTileLayout();
        l.Swap("claude", "settings");
        s.HubTileOrder = l.Order.ToArray();
        var back = AppSettings.FromJson(s.ToJson());
        Assert.Equal(l.Order, HubTileLayout.From(back.HubTileOrder).Order);
        Assert.Null(AppSettings.FromJson("{ \"Opacity\": 0.5 }").HubTileOrder); // файл без поля — раскладка по умолчанию
        Assert.True(HubTileLayout.From(AppSettings.FromJson("{ \"HubTileOrder\": [\"x\"] }").HubTileOrder).IsDefault);
    }

    [Fact]
    public void Xaml_EveryMovableTileHasName_AndEditControlsExist()
    {
        var x = Src("UI", "IslandWindow.xaml");
        foreach (var n in new[] { "HubClockTile", "HubClipTile", "HubLoadTile", "HubClaudeTile", "HubPomoTile", "HubCommandsTile", "HubBellTile",
                     "HoverAudioButton", "HubBtTile", "HubScreenshotTile", "HubShelfTile", "HubPickerTile", "HubScreenTextTile", "HubSettingsTile" })
            Assert.Contains($"x:Name=\"{n}\"", x);
        Assert.Contains("x:Name=\"HubEditButton\"", x);
        Assert.Contains("Click=\"HubEdit_Click\"", x);
        Assert.Contains("x:Name=\"HubEditOverlay\"", x);
        Assert.Contains("x:Name=\"HubEditHint\"", x);
        // в обычном виде пунктира и подсказки нет
        Assert.Matches("x:Name=\"HubEditHint\"[^>]*Visibility=\"Collapsed\"", x);
        Assert.Matches("x:Name=\"HubEditOverlay\"[^>]*Visibility=\"Collapsed\"", x);
    }

    [Fact]
    public void Code_EditModeIsInertOutsideEditing_NoTimersOrAnimations()
    {
        var c = Src("UI", "IslandWindow.HubEdit.cs");
        Assert.DoesNotContain("DispatcherTimer", c);
        Assert.DoesNotContain("Storyboard", c);
        Assert.DoesNotContain("BeginAnimation", c);
        // клики плиток глушатся только в режиме правки
        Assert.Contains("if (_hubEdit) e.Handled = true;", c);
        Assert.Contains("if (!_hubEdit) return;", c);
        // плеер не входит в раскладку
        Assert.DoesNotContain("HubPlayerTile", c);
        Assert.DoesNotContain("HubWideTile", c);
        // цвета — от цвета текста темы, не фиксированные
        Assert.Contains("Resources[\"IslandText\"]", c);
    }

    [Fact]
    public void Code_CollapseClosesEditMode_AndSettingsLoadLayout()
    {
        var w = Src("UI", "IslandWindow.xaml.cs");
        int g = w.IndexOf("private void GoCompact()", System.StringComparison.Ordinal);
        Assert.True(g > 0);
        Assert.Contains("ExitHubEdit();", w.Substring(g, 400));
        Assert.Contains("LoadTileLayout(s);", w);
        var h = Src("UI", "IslandWindow.Hub.cs");
        Assert.Contains("AttachHubEdit();", h);
        Assert.Contains("RefreshHubEdit();", h); // листание страницы обновляет пунктир
    }

    [Fact]
    public void Code_ExitSavesOnlyWhenChanged()
    {
        var c = Src("UI", "IslandWindow.HubEdit.cs");
        Assert.Contains("if (_layoutDirty && _settings != null)", c);
        Assert.Contains("_tileLayout.IsDefault ? null", c);
    }

    [Fact]
    public void MainCells_HiddenTileDoesNotLeaveGap()
    {
        // все видны — ячейки по порядку
        Assert.Equal(new[] { 0, 1, 2, 3 }, HubTileLayout.MainCellsFor(new[] { true, true, true, true }));
        // скрыта вторая — остальные смыкаются, она уходит в конец
        Assert.Equal(new[] { 0, 3, 1, 2 }, HubTileLayout.MainCellsFor(new[] { true, false, true, true }));
        // скрыта первая
        Assert.Equal(new[] { 3, 0, 1, 2 }, HubTileLayout.MainCellsFor(new[] { false, true, true, true }));
        // скрыты две
        Assert.Equal(new[] { 0, 2, 3, 1 }, HubTileLayout.MainCellsFor(new[] { true, false, false, true }));
        // каждая ячейка занята ровно раз
        Assert.Equal(new[] { 0, 1, 2, 3 }, HubTileLayout.MainCellsFor(new[] { false, false, false, false }).OrderBy(x => x));
    }

    [Fact]
    public void Code_BtVisibilityChangeReflowsMainPage()
    {
        var bt = Src("UI", "IslandWindow.Bt.cs");
        Assert.Contains("ReflowMainTiles();", bt);
        var c = Src("UI", "IslandWindow.HubEdit.cs");
        Assert.Contains("HubTileLayout.MainCellsFor(", c);
        Assert.Contains("el.Visibility == Visibility.Visible", c);
    }
}
