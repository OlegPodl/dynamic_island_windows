using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv139uiTests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Src(string dir, string file) =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", dir, file))).Replace("\r\n", "\n");

    [Theory]
    [InlineData(0, "0 м")] [InlineData(-5, "0 м")] [InlineData(1, "<1 м")] [InlineData(59, "<1 м")]
    [InlineData(60, "1 м")] [InlineData(48 * 60, "48 м")] [InlineData(3599, "59 м")]
    [InlineData(3600, "1 ч")] [InlineData(3600 + 12 * 60, "1 ч 12 м")] [InlineData(3 * 3600 + 12 * 60 + 40, "3 ч 12 м")]
    public void Duration_Formats(long sec, string expected) => Assert.Equal(expected, ScreenTimeView.Duration(sec));

    [Fact]
    public void TileText_OffOrOn()
    {
        Assert.Equal("Экран · 3 ч 12 м", ScreenTimeView.TileText(true, 3 * 3600 + 12 * 60));
        Assert.Equal("Экран · выкл", ScreenTimeView.TileText(false, 99999));
        Assert.Equal("Экран · 0 м", ScreenTimeView.TileText(true, 0));
    }

    [Theory]
    [InlineData("ScreenTimeTodayButton")] [InlineData("ScreenTimeWeekButton")]
    public void ScreenTimeTabs_AreWideEnoughForText(string name)
    {
        // TV-180: стиль IslandButton задаёт ширину 36 (для значков) — подпись «Сегодня/Неделя» обрезалась; у вкладки своя ширина
        var line = Src("UI", "IslandWindow.xaml").Split('\n').Single(l => l.Contains("x:Name=\"" + name + "\""));
        var m = System.Text.RegularExpressions.Regex.Match(line, "\\sWidth=\"(\\d+)\"");
        Assert.True(m.Success && int.Parse(m.Groups[1].Value) >= 64, name);
    }

    [Fact]
    public void Lines_ExplorerShownAsSystem_OthersUntouched()
    {
        var l = ScreenTimeView.Lines(new[] { new ScreenTimeRow("explorer", 3), new ScreenTimeRow("Explorer", 2), new ScreenTimeRow("explorer.exe", 2), new ScreenTimeRow("chrome", 1), new ScreenTimeRow("explorer2", 1) });
        Assert.Equal(new[] { "Система", "Система", "Система", "chrome", "explorer2" }, l.Select(x => x.Name).ToArray());
    }

    [Fact]
    public void Lines_FractionRelativeToLongest_WithVisibleMinimum()
    {
        var l = ScreenTimeView.Lines(new[] { new ScreenTimeRow("A", 4000), new ScreenTimeRow("B", 2000), new ScreenTimeRow("C", 10) });
        Assert.Equal(1.0, l[0].Fraction, 3);
        Assert.Equal(0.5, l[1].Fraction, 3);
        Assert.Equal(0.04, l[2].Fraction, 3);
        Assert.Equal("A", l[0].Name);
        Assert.Empty(ScreenTimeView.Lines(new ScreenTimeRow[0]));
        Assert.Equal(0, ScreenTimeView.Lines(new[] { new ScreenTimeRow("Z", 0) })[0].Fraction);
    }

    [Fact]
    public void Subtitle_MentionsGamesOnlyIfAny()
    {
        Assert.Equal("всего за сегодня", ScreenTimeView.Subtitle(1, 0));
        Assert.Equal("всего за сегодня · из них игры 48 м", ScreenTimeView.Subtitle(1, 48 * 60));
        Assert.Equal("всего за неделю", ScreenTimeView.Subtitle(7, 0));
    }

    [Fact]
    public void Layout_HasScreenTile_AndOldSavedLayoutsKeepArrangement()
    {
        var l = new HubTileLayout();
        Assert.Equal(17, HubTileLayout.Total);
        Assert.Equal(1, l.PageOf("screen"));
        // раскладка владельца-подобная: 16 плиток (с wifi/btradio, без screen) — не сбрасывается, «screen» встаёт в первую пустую ячейку
        var cells = new string?[HubTileLayout.CellCount];
        string[] all = { "clock", "clip", "load", "claude", "pomo", "commands", "bell", "audio", "screenshot", "shelf", "picker", "screentext", "settings", "wifi", "btradio", "bt" };
        for (int i = 0; i < 4; i++) cells[i] = all[i];
        for (int i = 4; i < all.Length; i++) cells[i + 2] = all[i]; // со смещением: ячейки инструментов 0 и 1 пустые
        var r = HubTileLayout.FromCells(cells);
        Assert.False(r.IsDefault);
        Assert.Equal("screen", r.ToolPage[0]);
        Assert.Equal("pomo", r.ToolPage[2]);
        Assert.Equal(17, r.Order.Count);
    }

    [Fact]
    public void Wiring_NoTimers_DataOnOpen_NamesAsPlainText()
    {
        var s = Src("UI", "IslandWindow.ScreenTime.cs");
        Assert.DoesNotContain("DispatcherTimer", s);
        Assert.DoesNotContain("new Thread", s);
        Assert.Contains("_screenTime.Top(", s);
        Assert.Contains("_screenTime.Total(", s);
        Assert.DoesNotContain("Inlines", s);                        // имя — только Text, без разметки
        Assert.DoesNotContain("XamlReader", s);
        Assert.Contains("TextTrimming = TextTrimming.CharacterEllipsis", s);
        var main = Src("UI", "IslandWindow.xaml.cs");
        Assert.Contains("case IslandScreen.ScreenTime:", main);
        Assert.Contains("ScreenTimeLayer", main);
        Assert.Contains("UpdateScreenTile(); // экранное время", main);
        Assert.Contains("[\"screen\"] = HubScreenTile", Src("UI", "IslandWindow.HubEdit.cs"));
        Assert.Contains("_island?.AttachScreenTime(ScreenTime);", Src("", "App.xaml.cs"));
    }

    [Fact]
    public void Settings_ToggleAndClearWithConfirm()
    {
        var x = Src("UI", "SettingsWindow.xaml");
        Assert.Contains("x:Name=\"ScreenTimeBox\"", x);
        Assert.Contains("x:Name=\"ScreenTimeClearButton\"", x);
        Assert.Contains("x:Name=\"ScreenTimeClearConfirm\"", x);
        var c = Src("UI", "SettingsWindow.xaml.cs");
        Assert.Contains("_settings.ScreenTimeEnabled = ScreenTimeBox.IsChecked == true;", c);
        Assert.Contains("App.ScreenTime?.SetEnabled(_settings.ScreenTimeEnabled);", c);
        Assert.Contains("App.ScreenTime?.Clear();", c);
        // Clear только из ветки подтверждения
        int i = c.IndexOf("private void ScreenTimeClearYes_Click", System.StringComparison.Ordinal);
        Assert.True(i > 0);
        Assert.Contains("Clear()", c.Substring(i, 400));
        int j = c.IndexOf("private void ScreenTimeClear_Click", System.StringComparison.Ordinal);
        Assert.DoesNotContain("Clear()", c.Substring(j, c.IndexOf("private void ScreenTimeClearYes_Click", System.StringComparison.Ordinal) - j));
    }
}
