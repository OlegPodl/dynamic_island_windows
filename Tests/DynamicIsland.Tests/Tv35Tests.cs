using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-35: оформление меню трея.</summary>
public class Tv35Tests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
    private static string Src(params string[] p) => File.ReadAllText(Path.Combine(p.Prepend(Root()).ToArray()));

    [Fact]
    public void Palette_LightIsLightAndDarkIsDark()
    {
        var l = TrayPalette.For(true);
        var d = TrayPalette.For(false);
        Assert.True(l.Back.GetBrightness() > 0.9f);
        Assert.True(d.Back.GetBrightness() < 0.25f);
        Assert.True(l.Text.GetBrightness() < 0.2f);   // текст читается на фоне своей темы
        Assert.True(d.Text.GetBrightness() > 0.9f);
        Assert.NotEqual(l.Hover, l.Back);
        Assert.NotEqual(d.Hover, d.Back);
    }

    [Fact]
    public void Tray_ItemsKeepActions_AndStyleIsApplied()
    {
        var s = Src("Services", "TrayService.cs");
        Assert.Contains("app.TogglePill()", s);
        Assert.Contains("app.OpenSettings()", s);
        Assert.Contains("app.ShowTestNotification()", s);
        Assert.Contains("app.ExitApp()", s);
        Assert.Contains("TrayMenuStyle.Apply(menu)", s);
    }

    [Fact]
    public void Style_NoTimersNoNewLibs_ThemeReadOnOpening()
    {
        var s = Src("Services", "TrayMenuStyle.cs");
        Assert.DoesNotContain("Timer", s);
        Assert.Contains("menu.Opening +=", s);
        Assert.Contains("SystemUsesLightTheme()", s);
        Assert.Contains("Segoe UI Variable Text", s);
        Assert.Contains("Segoe Fluent Icons", s);
    }
}
