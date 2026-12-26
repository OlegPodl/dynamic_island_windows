using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv138uiTests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Src(string dir, string file) =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", dir, file))).Replace("\r\n", "\n");

    private static readonly string[] Old14 =
        { "clock", "clip", "load", "claude", "pomo", "commands", "bell", "audio", "screenshot", "shelf", "picker", "screentext", "settings", "bt" };

    [Fact]
    public void Default_HasBothRadioTiles_OnToolPage()
    {
        var l = new HubTileLayout();
        Assert.Equal(17, HubTileLayout.Total);
        Assert.Equal(1, l.PageOf("wifi"));
        Assert.Equal(1, l.PageOf("btradio"));
        Assert.Equal(17, l.Order.Distinct().Count());
    }

    [Fact]
    public void SavedCells_WithoutRadioTiles_KeepArrangementAndGetNewOnesInFreeCells()
    {
        var cells = new string?[HubTileLayout.CellCount];
        for (int i = 0; i < 4; i++) cells[i] = Old14[i];
        // инструменты вразброс, с пропусками; первая пустая — ячейка 1 (индекс 5)
        string[] tools = { "pomo", null!, "commands", "bell", null!, "audio", "screenshot", "shelf", "picker", "screentext", "settings", "bt" };
        for (int i = 0; i < tools.Length; i++) cells[4 + i] = tools[i];
        var l = HubTileLayout.FromCells(cells);
        Assert.False(l.IsDefault);
        Assert.Equal("pomo", l.ToolPage[0]);
        Assert.Equal("commands", l.ToolPage[2]);
        Assert.Equal("wifi", l.ToolPage[1]);       // первые пустые
        Assert.Equal("btradio", l.ToolPage[4]);
        Assert.Equal("screen", l.ToolPage[12]);   // третья новая — в следующую пустую
        Assert.Equal("bt", l.ToolPage[11]);
        Assert.Equal(17, l.Order.Count);
    }

    [Fact]
    public void LegacyOrderOf14_GainsRadioTiles_WithoutReset()
    {
        var legacy = Old14.Reverse().ToArray();
        var l = HubTileLayout.From(legacy);
        Assert.Equal(legacy.Concat(new[] { "wifi", "btradio", "screen" }), l.Order);
        Assert.Equal(legacy.Take(4), l.Page(0));
    }

    [Fact]
    public void SavedCells_Garbage_StillResetsToDefault()
    {
        var cells = new string?[HubTileLayout.CellCount];
        for (int i = 0; i < 13; i++) cells[i] = Old14[i];   // не хватает «bt» и новых — это уже не «старая целая» раскладка
        Assert.True(HubTileLayout.FromCells(cells).IsDefault);
    }

    [Fact]
    public void Label_ShowsNameAndState()
    {
        Assert.Equal("Wi-Fi · вкл", RadioView.Label(RadioKind.WiFi, new RadioState(true, true, true)));
        Assert.Equal("Wi-Fi · выкл", RadioView.Label(RadioKind.WiFi, new RadioState(true, true, false)));
        Assert.Equal("Bluetooth · недоступно", RadioView.Label(RadioKind.Bluetooth, new RadioState(true, false, false)));
    }

    [Fact]
    public void Visible_OnlyIfRadioPresent()
    {
        Assert.False(RadioView.Visible(RadioState.None));
        Assert.True(RadioView.Visible(new RadioState(true, false, false)));
    }

    [Fact]
    public void Hint_SaysWhatClickDoes()
    {
        Assert.Contains("выключить", RadioView.Hint(RadioKind.WiFi, new RadioState(true, true, true)));
        Assert.Contains("включить", RadioView.Hint(RadioKind.WiFi, new RadioState(true, true, false)));
        Assert.Contains("недоступно", RadioView.Hint(RadioKind.WiFi, new RadioState(true, false, false)));
    }

    [Fact]
    public void Wiring_EventsThroughDispatcher_NoPollingNoTimers()
    {
        var s = Src("UI", "IslandWindow.Radio.cs");
        Assert.Contains("state.Changed += (_, _) => Dispatcher.BeginInvoke(new Action(OnRadioChanged));", s);
        Assert.Contains("finally { _ = Dispatcher.BeginInvoke(", s);
        Assert.DoesNotContain("DispatcherTimer", s);
        Assert.DoesNotContain("new Thread", s);
        Assert.Contains("_radioState.TargetOn(kind)", s);                 // нажатие только через CanToggle
        Assert.Contains("if (target == null || _radioBusy[i]) return;", s);
        Assert.Contains("|| _hubEdit) return;", s);                       // в режиме расстановки плитка не переключает
        Assert.Contains("RefreshRadios(); // Wi-Fi/Bluetooth: перечитать при показе хаба", Src("UI", "IslandWindow.xaml.cs"));
        var ed = Src("UI", "IslandWindow.HubEdit.cs");
        Assert.Contains("[\"wifi\"] = HubWifiTile, [\"btradio\"] = HubBtRadioTile", ed);
        Assert.Contains("_radios?.Dispose();", Src("", "App.xaml.cs"));
    }

    [Fact]
    public void Tiles_StartHidden_AndHaveNames()
    {
        var x = Src("UI", "IslandWindow.xaml");
        foreach (var n in new[] { "HubWifiTile", "HubBtRadioTile" })
        {
            int i = x.IndexOf($"x:Name=\"{n}\"", System.StringComparison.Ordinal);
            Assert.True(i > 0);
            var head = x.Substring(i, x.IndexOf('>', i) - i);
            Assert.Contains("Visibility=\"Collapsed\"", head);
        }
        Assert.Contains("AutomationProperties.AutomationId=\"HubWifiButton\"", x);
        Assert.Contains("AutomationProperties.AutomationId=\"HubBtRadioButton\"", x);
    }
}
