using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-65ui: HUD смены раскладки — тот же слой, что Caps/Num; «RU» крупно, имя языка ниже, без полосы; галочка.</summary>
public class Tv65uiTests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
    private static string Src(params string[] p) => File.ReadAllText(Path.Combine(p.Prepend(Root()).ToArray()));

    [Fact]
    public void LayoutHud_UsesSameCore_ShortAsTitle_NameAsBody_NoBar()
    {
        var h = Src("UI", "IslandWindow.Hud.cs");
        Assert.Contains("ShowHudCore(null, ch.Short, ch.Name, LayoutGlyph, 0, bar: false);", h);
        Assert.Contains("ShowHudCore(ev.Kind, HudView.Title(ev.Kind), HudView.Body(ev), HudFilter.Glyph(ev), HudView.Fill(ev), bar: !HudView.IsLock(ev.Kind));", h);
        Assert.Contains("layout.Changed += OnLayoutChanged;", h);
        Assert.Contains("_layout.Changed -= OnLayoutChanged;", h);
        Assert.Contains("DetachLayout();", Src("UI", "IslandWindow.xaml.cs"));
    }

    [Fact]
    public void Core_SameRulesAsLockHud_NoInterruptNoTimers()
    {
        var h = Src("UI", "IslandWindow.Hud.cs");
        int a = h.IndexOf("private void ShowHudCore(", StringComparison.Ordinal);
        var core = h[a..];
        Assert.Contains("if (Dormant) return;", core);
        Assert.Contains("if (!update && (_state != IslandState.Compact || _hovered)) return;", core); // не перебиваем уведомление и раскрытую
        Assert.Contains("HudBar.Visibility = bar ? Visibility.Visible : Visibility.Collapsed;", core);
        Assert.DoesNotContain("new DispatcherTimer", h);
    }

    [Fact]
    public void ClickOnLayoutHud_DoesNotToggleMute()
    {
        var h = Src("UI", "IslandWindow.Hud.cs");
        Assert.Contains("private HudKind? _hudKind;", h);
        Assert.Contains("_hudKind is not HudKind k || !HudView.ClickTogglesMute(k)", h);
    }

    [Fact]
    public void App_CreatesAttachesEnablesDisposes()
    {
        var a = Src("App.xaml.cs");
        int create = a.IndexOf("_layout = new KeyboardLayoutService(a => Dispatcher.BeginInvoke(a));", StringComparison.Ordinal);
        int attach = a.IndexOf("_island.AttachLayout(_layout);", StringComparison.Ordinal);
        int enable = a.IndexOf("_layout.SetEnabled(Settings.KeyboardLayoutHudEnabled);", StringComparison.Ordinal);
        Assert.True(create > 0 && attach > create && enable > attach, "подписка до включения");
        Assert.Contains("_layout?.Dispose();", a);
    }

    [Fact]
    public void Settings_ToggleAppliesLive()
    {
        var c = Src("UI", "SettingsWindow.xaml.cs");
        Assert.Contains("LayoutHudBox.IsChecked = settings.KeyboardLayoutHudEnabled;", c);
        Assert.Contains("_settings.KeyboardLayoutHudEnabled = LayoutHudBox.IsChecked == true;", c);
        Assert.Contains("((App)Application.Current).Layout?.SetEnabled(_settings.KeyboardLayoutHudEnabled)", c);
        Assert.Contains("Checked=\"LayoutHud_Changed\" Unchecked=\"LayoutHud_Changed\"", Src("UI", "SettingsWindow.xaml"));
    }
}
