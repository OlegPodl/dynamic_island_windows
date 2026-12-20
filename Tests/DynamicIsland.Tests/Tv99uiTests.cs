using System.IO;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv99uiTests
{
    private static string Src(string a, string b, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", a, b)));

    [Theory]
    [InlineData(0, null)] [InlineData(1, null)] [InlineData(-3, null)]
    [InlineData(2, "×2")] [InlineData(3, "×3")] [InlineData(99, "×99")] [InlineData(100, "×99+")] [InlineData(5000, "×99+")]
    public void RepeatBadge(int n, string? expected) => Assert.Equal(expected, RepeatText.Badge(n));

    [Theory]
    [InlineData("10", 10)] [InlineData(" 7 ", 7)] [InlineData("0", 0)] [InlineData("500", 120)] [InlineData("120", 120)]
    public void MergeInput_Valid(string t, int exp) => Assert.Equal(exp, MergeSecondsInput.Parse(t));

    [Theory]
    [InlineData(null)] [InlineData("")] [InlineData("  ")] [InlineData("abc")] [InlineData("-5")] [InlineData("1.5")] [InlineData("+3")]
    public void MergeInput_Invalid_KeepsOld(string? t) => Assert.Null(MergeSecondsInput.Parse(t));

    [Fact]
    public void Toggle_MuteUnmute()
    {
        var m = MergeSecondsInput.Toggle(null, "app.a", false);
        Assert.Equal(new[] { "app.a" }, m);
        m = MergeSecondsInput.Toggle(m, "APP.A", false); // без повторов, регистр не важен
        Assert.Equal(new[] { "APP.A" }, m);
        m = MergeSecondsInput.Toggle(m, "app.b", false);
        Assert.Equal(2, m!.Length);
        m = MergeSecondsInput.Toggle(m, "app.a", true);
        Assert.Equal(new[] { "app.b" }, m);
        Assert.Null(MergeSecondsInput.Toggle(m, "app.b", true));
        Assert.Null(MergeSecondsInput.Toggle(null, "x", true));
    }

    [Fact]
    public void Ui_AppListSkipsNullEntries()
    {
        var s = Src("UI", "SettingsWindow.xaml.cs");
        Assert.Contains("if (app is null) continue;", s);
    }

    [Fact]
    public void Ui_ShowsBadgeAndSettingsWired()
    {
        var w = Src("UI", "IslandWindow.xaml.cs");
        Assert.Contains("RepeatText.Badge(item.Repeat)", w);
        Assert.Contains("NotifRepeat.Visibility = rep == null ? Visibility.Collapsed : Visibility.Visible;", w);
        var s = Src("UI", "SettingsWindow.xaml.cs");
        Assert.Contains("_settings.NotificationMergeSeconds = n;", s);
        Assert.Contains("IsChecked = !NotificationPolicy.IsMuted(id, _settings.MutedNotificationApps)", s);
        Assert.Contains("MergeSecondsInput.Toggle(_settings.MutedNotificationApps, id, enabled)", s);
        Assert.Contains("Text = app.Name", s); // имя только текстом
    }
}
