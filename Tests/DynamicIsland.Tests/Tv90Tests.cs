using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>
/// Раскрытая пилюля: строки «Камера/Микрофон» под часами не вылезают за плитку; хаб из двух страниц
/// (главная и инструменты), листание стрелками внизу.
/// </summary>
public class Tv90Tests
{
    private static string Src(string a, string b, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", a, b));

    private static string Xaml() => Src("UI", "IslandWindow.xaml");

    private static string Between(string s, string from, string to)
    {
        int a = s.IndexOf(from, StringComparison.Ordinal);
        Assert.True(a >= 0, from);
        int b = s.IndexOf(to, a, StringComparison.Ordinal);
        Assert.True(b > a, to);
        return s[a..b];
    }

    private static double Attr(string tag, string name)
    {
        var m = Regex.Match(tag, $"\\b{name}=\"([0-9.]+)\"");
        Assert.True(m.Success, $"{name} в {tag}");
        return double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public void Pager_StartsOnMain_WalksBothWays_StopsAtEdges()
    {
        var p = new HubPager();
        Assert.Equal(0, p.Page);
        Assert.False(p.CanPrev);
        Assert.True(p.CanNext);
        Assert.False(p.Prev());
        Assert.Equal(0, p.Page);

        Assert.True(p.Next());
        Assert.Equal(1, p.Page);
        Assert.True(p.CanPrev);
        Assert.False(p.CanNext);
        Assert.False(p.Next());
        Assert.Equal(1, p.Page);

        Assert.True(p.Prev());
        Assert.Equal(0, p.Page);
        p.Next();
        p.Reset();
        Assert.Equal(0, p.Page);
        Assert.Equal(2, HubPager.Count);
    }

    /// <summary>
    /// Часы, дата и обе строки захвата помещаются по высоте плитки. Строка текста Segoe UI ≈ 1,33 кегля.
    /// Было: ряд 88 → внутри 68 при нужных 77, нижняя строка уходила за край плитки.
    /// </summary>
    [Fact]
    public void ClockTile_FitsClockDateAndBothCaptureLines()
    {
        var x = Xaml();
        var page = Between(x, "<Grid x:Name=\"HubMainPage\"", "</Grid.RowDefinitions>");
        var firstRow = Regex.Match(page, "<RowDefinition Height=\"([0-9]+)\" />");
        Assert.True(firstRow.Success);
        double row = double.Parse(firstRow.Groups[1].Value);

        // плитка: Margin 4 и Padding 6 по вертикали (стиль Tile)
        var tile = Between(x, "<Style x:Key=\"Tile\"", "</Style>");
        Assert.Contains("<Setter Property=\"Margin\" Value=\"4\" />", tile);
        Assert.Contains("<Setter Property=\"Padding\" Value=\"10,6\" />", tile);
        double inside = row - 4 * 2 - 6 * 2;

        var stack = Between(x, "<TextBlock x:Name=\"ClockText\"", "</StackPanel>");
        var sizes = Regex.Matches(stack, "<TextBlock [^>]*FontSize=\"([0-9.]+)\"").Select(m => double.Parse(m.Groups[1].Value)).ToList();
        Assert.Equal(4, sizes.Count); // часы, дата, камера, микрофон
        double need = sizes.Sum(s => Math.Ceiling(s * 1.33));
        Assert.True(need <= inside, $"нужно {need}, в плитке {inside}");
    }

    [Fact]
    public void ClockTile_ClipsInsteadOfDrawingOverNeighbours()
    {
        var clock = Between(Xaml(), "<Border x:Name=\"HubClockTile\" Style=\"{StaticResource Tile}\" Grid.Column=\"2\" Cursor=\"Arrow\">", "x:Name=\"HubWeather\"");
        Assert.Contains("<Grid ClipToBounds=\"True\">", clock);
    }

    [Fact]
    public void ToolsLiveOnSecondPage_TwoRowsOfFive_SameHubHeight()
    {
        var x = Xaml();
        var main = Between(x, "<Grid x:Name=\"HubMainPage\"", "<UniformGrid x:Name=\"HubToolsPage\"");
        Assert.DoesNotContain("ToolTile", main);
        Assert.Contains("x:Name=\"HubSlotA\"", main);
        Assert.Contains("x:Name=\"HubWideTile\"", main);

        var toolsTag = Between(x, "<UniformGrid x:Name=\"HubToolsPage\"", ">");
        Assert.Equal(2, Attr(toolsTag, "Rows"));
        Assert.Equal(5, Attr(toolsTag, "Columns"));
        Assert.Contains("Visibility=\"Collapsed\"", toolsTag);

        // 8 (поля) + 100 + 100 + 32 (листание) + 8 = 248 — высота хаба та же, подэкраны (PanelSize) не меняются
        Assert.Equal(200, Attr(toolsTag, "Height"));
        Assert.Contains("<RowDefinition Height=\"*\" /><RowDefinition Height=\"32\" />", x);
        Assert.Contains("new(548, 248)", Src("UI", "IslandWindow.xaml.cs"));
    }

    [Fact]
    public void PageArrows_AtBottom_Named_AndWiredToPager()
    {
        var nav = Between(Xaml(), "x:Name=\"HubPagePrev\"", "</StackPanel>");
        Assert.Contains("AutomationProperties.Name=\"Предыдущая страница\"", nav);
        Assert.Contains("x:Name=\"HubPageNext\"", nav);
        Assert.Contains("AutomationProperties.Name=\"Следующая страница\"", nav);
        Assert.Contains("Click=\"HubPageNext_Click\"", nav);

        var hub = Src("UI", "IslandWindow.Hub.cs");
        Assert.Contains("if (_hubPager.Prev()) OnHubPageChanged();", hub);
        Assert.Contains("if (_hubPager.Next()) OnHubPageChanged();", hub);
        Assert.Contains("HubPagePrev.IsEnabled = _hubPager.CanPrev;", hub);
        Assert.Contains("HubPageNext.IsEnabled = _hubPager.CanNext;", hub);
    }

    [Fact]
    public void Pip_OnlyInSlotOfMainPage_PageResetsOnCollapse()
    {
        var hub = Src("UI", "IslandWindow.Hub.cs");
        Assert.Contains("if (_currentLayer != HubLayer || _hubPager.Page != 0 ||", hub);
        Assert.Contains("_hubPager.Page == 0 && HubWideTile.Visibility == Visibility.Visible", hub);

        var win = Src("UI", "IslandWindow.xaml.cs");
        var compact = Between(win, "private void GoCompact()", "private void GoHover()");
        Assert.Contains("_hubPager.Reset();", compact);
        var hover = Between(win, "// Главный экран — хаб из плиток", "AnimateTo(HubSize());");
        Assert.Contains("ApplyHubPage();", hover);
    }

    [Fact]
    public void PageSwitch_NoAnimationsOrTimers()
    {
        var hub = Src("UI", "IslandWindow.Hub.cs");
        var pages = Between(hub, "// ---------- страницы хаба ----------", "/// <summary>\r\n    /// Слот A:".Replace("\r\n", hub.Contains("\r\n") ? "\r\n" : "\n"));
        Assert.DoesNotContain("Timer", pages);
        Assert.DoesNotContain("FadeTo", pages);
        Assert.DoesNotContain("BeginAnimation", pages);
    }
}
