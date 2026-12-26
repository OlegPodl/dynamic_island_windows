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
