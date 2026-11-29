using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>
/// TV-71: камера и микрофон сразу — видны обе точки. Раньше точки стояли в строку после даты в звёздной колонке:
/// длинный день недели её занимал, и оранжевая обрезалась (qa, shots/tv69-4r-both-zoom.png).
/// </summary>
public class Tv71Tests
{
    private static string Xaml([CallerFilePath] string here = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "UI", "IslandWindow.xaml"));

    private static string Between(string s, string from, string to)
    {
        int a = s.IndexOf(from, StringComparison.Ordinal);
        Assert.True(a >= 0, from);
        int b = s.IndexOf(to, a, StringComparison.Ordinal);
        Assert.True(b > a, to);
        return s[a..b];
    }

    [Fact]
    public void Compact_DotsNotInDateRow()
    {
        var dateRow = Between(Xaml(), "x:Name=\"CompactAudioGlyph\"", "</StackPanel>");
        Assert.DoesNotContain("CaptureCamDot", dateRow);
        Assert.DoesNotContain("CaptureMicDot", dateRow);
    }

    [Fact]
    public void Compact_DotsStackedNextToClock()
    {
        var x = Xaml();
        var clockCell = Between(x, "<TextBlock x:Name=\"CompactClock\"", "</Grid>");
        var stack = Between(clockCell, "<StackPanel x:Name=\"CaptureDots\"", "</StackPanel>");
        Assert.DoesNotContain("Orientation=\"Horizontal\"", stack.Split('\n')[0]); // столбиком: ширина одной точки
        Assert.Contains("HorizontalAlignment=\"Right\"", stack.Split('\n')[0]);
        int cam = stack.IndexOf("x:Name=\"CaptureCamDot\"", StringComparison.Ordinal);
        int mic = stack.IndexOf("x:Name=\"CaptureMicDot\"", StringComparison.Ordinal);
        Assert.True(cam > 0 && mic > cam);
    }

    [Fact]
    public void Media_DotsStackedVertically()
    {
        var x = Xaml();
        int cam = x.IndexOf("x:Name=\"CaptureCamDotMedia\"", StringComparison.Ordinal);
        int open = x.LastIndexOf("<StackPanel", cam, StringComparison.Ordinal);
        var tag = x[open..x.IndexOf('>', open)];
        Assert.DoesNotContain("Horizontal", tag);
        int close = x.IndexOf("</StackPanel>", cam, StringComparison.Ordinal);
        int mic = x.IndexOf("x:Name=\"CaptureMicDotMedia\"", StringComparison.Ordinal);
        Assert.True(mic > cam && mic < close, "обе точки в одном столбике");
    }
}
