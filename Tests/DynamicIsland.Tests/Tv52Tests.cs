using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-52: хаб из плиток вместо переключения экранов.</summary>
public class Tv52Tests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
    private static string Src(params string[] p) => File.ReadAllText(Path.Combine(p.Prepend(Root()).ToArray()));

    [Theory]
    [InlineData(0, "пусто")]
    [InlineData(1, "1 запись")]
    [InlineData(2, "2 записи")]
    [InlineData(4, "4 записи")]
    [InlineData(5, "5 записей")]
    [InlineData(11, "11 записей")]
    [InlineData(14, "14 записей")]
    [InlineData(21, "21 запись")]
    [InlineData(22, "22 записи")]
    public void RecordsText_Russian_Plurals(int n, string expected) => Assert.Equal(expected, HubView.RecordsText(n));

    [Fact]
    public void BtLowest_TakesMinimumKnownPercent()
    {
        Assert.Equal("40%", BtView.Lowest(new[] { new BtDevice("A", "a", 80), new BtDevice("B", "b", 40), new BtDevice("C", "c", null) }));
        Assert.Null(BtView.Lowest(new[] { new BtDevice("A", "a", null), new BtDevice("B", "b", 140) }));
        Assert.Null(BtView.Lowest(new BtDevice[0]));
    }

    [Fact]
    public void ComputeInRect_FitsVideoInsideTile_CenteredAboveStrip()
    {
        var tile = new PxRect(100, 50, 400, 200);
        var (host, thumb) = PipLayout.ComputeInRect(1920, 1080, tile, 1.0, PipLayout.StripDip)!.Value;
        Assert.Equal(tile, host);
        int availW = 400 - 2 * PipLayout.InsetDip, availH = 200 - 2 * PipLayout.InsetDip - PipLayout.StripDip;
        Assert.True(thumb.W <= availW && thumb.H <= availH);
        Assert.True(thumb.W == availW || thumb.H == availH);          // упирается хотя бы в одну сторону
        Assert.True(Math.Abs(thumb.W * 1080 - thumb.H * 1920) < 1920); // пропорции сохранены
        Assert.Equal(PipLayout.InsetDip + (availW - thumb.W) / 2, thumb.X);
        Assert.True(thumb.Y + thumb.H <= 200 - PipLayout.StripDip);   // кнопки не перекрыты
    }

    [Fact]
    public void ComputeInRect_RejectsGarbage()
    {
        Assert.Null(PipLayout.ComputeInRect(0, 100, new PxRect(0, 0, 400, 200), 1, 0));
        Assert.Null(PipLayout.ComputeInRect(100, 100, new PxRect(0, 0, 0, 200), 1, 0));
        Assert.Null(PipLayout.ComputeInRect(100, 100, new PxRect(0, 0, 10, 10), 1, 30)); // плитка меньше рамки и полосы
    }

    [Fact]
    public void ScreenStack_PlayerOpensOverHub_BackReturnsToHub_MediaListReturnsToPlayer()
    {
        var s = new ScreenStack();
        s.Open(IslandScreen.Player);
        s.Open(IslandScreen.MediaList);
        Assert.True(s.Back());
        Assert.Equal(IslandScreen.Player, s.Current);
        Assert.True(s.Back());
        Assert.Equal(IslandScreen.Main, s.Current);
    }

    [Fact]
    public void Hub_Xaml_ToolTilesAreNamedForAccessibility_AndBackButtonsAreVisiblePlates()
    {
        XNamespace w = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        var doc = XDocument.Parse(Src("UI", "IslandWindow.xaml"));
        foreach (var id in new[] { "HubPomodoroButton", "HubCommandsButton", "HoverBellButton", "HoverAudioButton", "HubSettingsButton", "HubClipTile", "HubClaudeTile", "HubPlayerTile" })
        {
            var e = doc.Descendants().Single(x => (string?)x.Attribute("AutomationProperties.AutomationId") == id);
            Assert.False(string.IsNullOrWhiteSpace((string?)e.Attribute("AutomationProperties.Name")), id);
        }
        foreach (var id in new[] { "PlayerBackButton", "MediaListBackButton", "ClipListBackButton", "AudioListBackButton", "NotifListBackButton", "CommandsListBackButton" })
        {
            var b = doc.Descendants(w + "Button").Single(x => (string?)x.Attribute("AutomationProperties.AutomationId") == id);
            Assert.Equal("{StaticResource BackPlate}", (string?)b.Attribute("Style")); // заметная плашка, не голая стрелка
            Assert.Equal("Back_Click", (string?)b.Attribute("Click"));
        }
    }

    [Fact]
    public void Hub_HasNoOwnTimers_AndPlayerClickDoesNotLeakToPill()
    {
        var hub = Src("UI", "IslandWindow.Hub.cs");
        Assert.DoesNotContain("DispatcherTimer", hub);
        Assert.DoesNotContain("Task.Delay", hub);
        int a = hub.IndexOf("private void HubPlayer_Click", StringComparison.Ordinal);
        Assert.Contains("e.Handled = true;", hub.Substring(a, 200)); // иначе Pill_Click откроет приложение плеера на новом экране
    }

    [Fact]
    public void CommandRow_RunsOnlyWhenPressStartedOnSameRow()
    {
        var hub = Src("UI", "IslandWindow.Hub.cs");
        int a = hub.IndexOf("private int BuildCommandsList", StringComparison.Ordinal);
        var body = hub.Substring(a, 1600);
        Assert.Contains("MouseLeftButtonDown +=", body);
        Assert.Contains("MouseLeave +=", body);
        int up = body.IndexOf("MouseLeftButtonUp +=", StringComparison.Ordinal);
        int guard = body.IndexOf("if (!pressed) return;", up, StringComparison.Ordinal);
        int run = body.IndexOf("CommandLauncher.Run(", up, StringComparison.Ordinal);
        Assert.True(guard > up && run > guard, "проверка нажатия должна стоять до запуска");
    }

    [Fact]
    public void Hub_ClipTileShowsOnlyCount_NeverContent()
    {
        var clip = Src("UI", "IslandWindow.Clip.cs");
        Assert.Contains("HubView.RecordsText", clip);
        Assert.DoesNotContain("HubClipCount.Text = _clip.Items[", clip);
        Assert.DoesNotContain(".Text)", clip.Substring(clip.IndexOf("private void UpdateClipButtons", StringComparison.Ordinal), 500));
    }

    [Fact]
    public void PipHost_HoverKeepsPillExpanded()
    {
        Assert.Contains("MouseEnter", Src("UI", "PipHostWindow.cs"));
        Assert.Contains("PipHostHover", Src("UI", "IslandWindow.Pip.cs"));
        Assert.Contains("_collapseTimer.Stop()", Src("UI", "IslandWindow.Hub.cs"));
    }
}

public class Tv52BenchIdTests
{
    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("fe1", ".fe1")]
    [InlineData("a b", "")]          // пробел, слэш, точка и прочее — не принимаем в имя мьютекса и канала
    [InlineData("a\b", "")]
    [InlineData("12345678901234567", "")]
    public void Suffix_AcceptsOnlyShortAlnum(string? id, string expected) =>
        Assert.Equal(expected, DynamicIsland.Core.BenchMode.Suffix(_ => id));
}
