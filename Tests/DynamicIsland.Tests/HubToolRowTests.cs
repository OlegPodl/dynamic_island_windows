using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>Инструменты хаба (страница 2, 5 в ряд): подписи не обрезаются — узкие поля и Viewbox DownOnly.</summary>
public class HubToolRowTests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    private static string Row()
    {
        var x = File.ReadAllText(Path.Combine(Root(), "UI", "IslandWindow.xaml"));
        int s = x.IndexOf("<!-- Ряд инструментов -->", StringComparison.Ordinal);
        int e = x.IndexOf("<!-- Конец страницы инструментов -->", s, StringComparison.Ordinal);
        return x[s..e];
    }

    [Fact]
    public void EveryTile_UsesNarrowToolTile()
    {
        var row = Row();
        int tiles = Regex.Matches(row, "<Border [^>]*Style=\"\\{StaticResource ToolTile\\}\"").Count;
        Assert.True(tiles >= 8, $"плиток {tiles}");
        Assert.DoesNotContain("Style=\"{StaticResource Tile}\"", row);
        var x = File.ReadAllText(Path.Combine(Root(), "UI", "IslandWindow.xaml"));
        Assert.Contains("<Style x:Key=\"ToolTile\" TargetType=\"Border\" BasedOn=\"{StaticResource Tile}\">", x);
    }

    [Fact]
    public void EveryLabel_ShrinksInsteadOfClipping()
    {
        var row = Row();
        var labels = Regex.Matches(row, "<TextBlock [^>]*FontSize=\"12\"[^>]*/>");
        Assert.True(labels.Count >= 8, $"подписей {labels.Count}");
        foreach (Match m in labels)
        {
            var before = row[..m.Index];
            Assert.EndsWith("<Viewbox StretchDirection=\"DownOnly\" Margin=\"0,6,0,0\" HorizontalAlignment=\"Center\">", before);
        }
    }
}
