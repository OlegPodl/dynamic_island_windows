using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-39ui: HUD громкости/микрофона/яркости в пилюле.</summary>
public class Tv39uiTests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
    private static string Src(params string[] p) => File.ReadAllText(Path.Combine(p.Prepend(Root()).ToArray()));

    [Theory]
    [InlineData(HudKind.Volume, "Громкость")]
    [InlineData(HudKind.Microphone, "Микрофон")]
    [InlineData(HudKind.Brightness, "Яркость")]
    public void Title_PerKind(HudKind k, string t) => Assert.Equal(t, HudView.Title(k));

    [Fact]
    public void Body_AndFill()
    {
        Assert.Equal("58%", HudView.Body(new HudEvent(HudKind.Volume, 58, false)));
        Assert.Equal("Без звука", HudView.Body(new HudEvent(HudKind.Volume, 58, true)));
        Assert.Equal(0.58, HudView.Fill(new HudEvent(HudKind.Volume, 58, false)), 3);
        Assert.Equal(0, HudView.Fill(new HudEvent(HudKind.Volume, 58, true)));
        Assert.Equal(1, HudView.Fill(new HudEvent(HudKind.Brightness, 400, false)));
        Assert.Equal(0, HudView.Fill(new HudEvent(HudKind.Brightness, -5, false)));
    }

    [Fact]
    public void Window_HudIsOnlyOverCompact_NoNewTimers_ResetOnFinish()
    {
        var s = Src("UI", "IslandWindow.Hud.cs");
        Assert.Contains("_state != IslandState.Compact || _hovered", s);
        Assert.Contains("if (Dormant) return;", s);
        Assert.Contains("catch (Exception ex)", s);
        Assert.DoesNotContain("new DispatcherTimer", s);
        Assert.Contains("ResetHud();", Src("UI", "IslandWindow.xaml.cs"));
        Assert.Contains("_island.AttachHud(_hud)", Src("App.xaml.cs"));
    }
}
