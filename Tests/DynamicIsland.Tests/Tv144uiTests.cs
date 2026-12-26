using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv144uiTests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Src(string dir, string file) =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", dir, file))).Replace("\r\n", "\n");

    [Fact]
    public void Switcher_ListensToInterceptKeys_ForAltTab_AndUnsubscribesOnClose()
    {
        var s = Src("UI", "SwitcherWindow.cs");
        Assert.Contains("_app.SwitcherKey += OnInterceptKey;", s);
        Assert.Contains("if (_app != null) _app.SwitcherKey -= OnInterceptKey;", s);   // иначе окно и его дерево живут вечно
        Assert.Contains("case InterceptAction.SwitcherNext: Step(false); break;", s);
        Assert.Contains("case InterceptAction.SwitcherPrev: Step(true); break;", s);
        Assert.Contains("case InterceptAction.SwitcherCommit: Go(); break;", s);        // Alt отпущен — перейти в выбранное
        Assert.Contains("case InterceptAction.SwitcherCancel: CloseNow(); break;", s);  // Esc
        Assert.Contains("if (_closing) return;", s);
        Assert.Contains("Application.Current as App", s);                               // в чужом хосте (стенд) не падаем
    }

    [Fact]
    public void Settings_HasInterceptToggle_WithBothNotes_OnKeysPage()
    {
        var x = Src("UI", "SettingsWindow.xaml");
        var c = Src("UI", "SettingsWindow.xaml.cs");
        int keys = x.IndexOf("x:Name=\"PageKeys\"", System.StringComparison.Ordinal);
        int sys = x.IndexOf("x:Name=\"PageSystem\"", System.StringComparison.Ordinal);
        int box = x.IndexOf("x:Name=\"InterceptBox\"", System.StringComparison.Ordinal);
        Assert.True(keys < box && box < sys);
        Assert.Contains("Перехватывать Win и Alt+Tab", x);
        Assert.Contains("InterceptBox.IsChecked = settings.InterceptWinTabEnabled;", c);
        Assert.Contains("InterceptUipiNote.Text = KeyInterceptService.UipiNote;", c);
        Assert.Contains("InterceptPrivacyNote.Text = KeyInterceptService.PrivacyNote;", c);
        Assert.Contains("((App)Application.Current).SetInterceptEnabled(_settings.InterceptWinTabEnabled);", c);
        Assert.Contains("if (!_ready) return;\n        _settings.InterceptWinTabEnabled", c);
    }
}

public class Tv144uiByHookTests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Src(string dir, string file) =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", dir, file))).Replace("\r\n", "\n");

    [Fact]
    public void ByHook_WindowIsNotActivated_ForegroundStaysWithUser()
    {
        var s = Src("UI", "SwitcherWindow.cs");
        Assert.Contains("ShowActivated = !byHook;", s);
        Assert.Contains("if (byHook) return; // фокус не берём", s);
        Assert.Contains("_current = new SwitcherWindow(service, rows, topOffset, text, background, accent, byHook);", s);
        int ret = s.IndexOf("if (byHook) return;", System.StringComparison.Ordinal);
        int act = s.IndexOf("w.Activate();", System.StringComparison.Ordinal);
        Assert.True(ret > 0 && ret < act);                                       // возврат раньше Activate/Focus
    }

    [Fact]
    public void Island_DetectsAltTab_AltDownWinUpAndHookActive()
    {
        var s = Src("UI", "IslandWindow.Switcher.cs");
        Assert.Contains("Intercept?.Active == true && IsDown(0x12) && !IsDown(0x5B) && !IsDown(0x5C)", s);
        Assert.Contains("OpenedByHook());", s);
    }
}
