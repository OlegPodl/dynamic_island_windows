using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-46ui: подключение HUD Caps/Num Lock и галочка в настройках.</summary>
public class Tv46uiTests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
    private static string Src(params string[] p) => File.ReadAllText(Path.Combine(p.Prepend(Root()).ToArray()));

    [Fact]
    public void Settings_LockKeysToggleIsWiredBothWaysAndAppliesLive()
    {
        var x = Src("UI", "SettingsWindow.xaml");
        Assert.Contains("x:Name=\"LockKeysBox\"", x);
        Assert.Contains("Checked=\"LockKeys_Changed\"", x);
        var s = Src("UI", "SettingsWindow.xaml.cs");
        Assert.Contains("LockKeysBox.IsChecked = settings.LockKeysHudEnabled", s);
        Assert.Contains("_settings.LockKeysHudEnabled = LockKeysBox.IsChecked == true", s);
        Assert.Contains("LockKeys?.SetEnabled(_settings.LockKeysHudEnabled)", s);
    }

    [Fact]
    public void App_StartsServiceWithSettingAttachesAndDisposes()
    {
        var a = Src("App.xaml.cs");
        Assert.Contains("_lockKeys.Start(", a);
        Assert.Contains("Settings.LockKeysHudEnabled", a);
        Assert.Contains("_island.AttachLockKeys(_lockKeys)", a);
        Assert.Contains("_lockKeys?.Dispose()", a);
    }

    [Fact]
    public void Hud_HidesBarForLockKeys()
    {
        var h = Src("UI", "IslandWindow.Hud.cs");
        // TV-65ui: общий ShowHudCore; для Caps/Num полоса выключается параметром bar
        Assert.Contains("bar: !HudView.IsLock(ev.Kind)", h);
        Assert.Contains("HudBar.Visibility = bar ? Visibility.Visible : Visibility.Collapsed;", h);
        Assert.Contains("lk.Shown += OnHud", h);
    }
}
