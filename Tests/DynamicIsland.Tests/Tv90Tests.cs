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
    public void Header_HoldsGreetingDateClockAndBothCaptureLines_NotATile()
    {
        var x = Xaml();
        var header = Between(x, "<Border x:Name=\"HubClockTile\"", "</Border>");
        Assert.DoesNotContain("StaticResource Tile", header.Split('\n')[0]); // шапка — не плитка: не двигается в правке
        foreach (var name in new[] { "HubGreeting", "DateText", "HubWeather", "HubCaptureCam", "HubCaptureMic", "ClockText" })
            Assert.Contains($"x:Name=\"{name}\"", header);
        // первая строка страницы — Auto: шапка по высоте содержимого, строки камеры/микрофона её растягивают, а не обрезаются
        var page = Between(x, "<Grid x:Name=\"HubMainPage\"", "</Grid.RowDefinitions>");
        Assert.Contains("<RowDefinition Height=\"Auto\" />", page);
    }

    [Fact]
    public void ToolsLiveOnSecondPage_ThreeRowsOfFive_SameHubHeight()
    {
        var x = Xaml();
        var main = Between(x, "<Grid x:Name=\"HubMainPage\"", "<Grid x:Name=\"HubToolsPage\"");
        Assert.DoesNotContain("ToolTile", main);
        Assert.Contains("x:Name=\"HubSlotA\"", main);
        Assert.Contains("x:Name=\"HubWideTile\"", main);

        var toolsTag = Between(x, "<Grid x:Name=\"HubToolsPage\"", ">");
        Assert.Equal(3, Regex.Matches(Between(x, "<Grid x:Name=\"HubToolsPage\"", "</Grid.RowDefinitions>"), "<RowDefinition Height=\"\\*\" />").Count);
        Assert.Equal(5, Regex.Matches(Between(x, "<Grid x:Name=\"HubToolsPage\"", "</Grid.ColumnDefinitions>"), "<ColumnDefinition Width=\"\\*\" />").Count);
        Assert.Contains("Visibility=\"Collapsed\"", toolsTag);

        // вертикальный хаб (TV-132): шапка, плеер/уведомления, Pomodoro, буфер, плитки + 32 (листание) = 492; подэкраны (PanelSize) не ниже
        Assert.Equal(300, Attr(toolsTag, "Height"));
        Assert.Contains("<RowDefinition Height=\"*\" /><RowDefinition Height=\"32\" />", x);
        Assert.Contains("new(548, 492)", Src("UI", "IslandWindow.xaml.cs"));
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
        Assert.Contains("bool main = _hubPager.Page == 0;", hub);
        Assert.Contains("(HubWideTile.Visibility == Visibility.Visible ? HubWideRowHeight : 0)", hub);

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
