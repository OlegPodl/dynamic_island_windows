using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class SwitcherUiTests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Src(string dir, string file) =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", dir, file))).Replace("\r\n", "\n");

    private static SwitchWindow W(string title, string exe = "app.exe", bool min = false, bool elev = false) => new(1, 1, title, exe, null, min, elev);

    [Fact]
    public void Sub_ExeStateAndElevation()
    {
        Assert.Equal("app.exe", SwitcherList.SubOf(W("t")));
        Assert.Equal("app.exe · свёрнуто", SwitcherList.SubOf(W("t", min: true)));
        Assert.Equal("app.exe · от администратора", SwitcherList.SubOf(W("t", elev: true)));
        Assert.Equal("app.exe · свёрнуто · от администратора", SwitcherList.SubOf(W("t", min: true, elev: true)));
        Assert.Equal("", SwitcherList.SubOf(W("t", exe: "")));
    }

    [Fact]
    public void Rows_EmptyTitleFallsBackToExeThenGeneric()
    {
        var r = SwitcherList.Rows(new[] { W("Заголовок"), W("  ", "notepad.exe"), W("", "") });
        Assert.Equal(new[] { "Заголовок", "notepad.exe", "Окно" }, r.Select(x => x.Title));
    }

    [Theory]
    [InlineData(1, 3, 1)]
    [InlineData(2, 2, 1)]   // удалили последнюю — выбор на новую последнюю
    [InlineData(0, 0, -1)]  // список опустел
    [InlineData(5, 3, 2)]
    public void SelectionAfterRemove(int removed, int count, int expected) => Assert.Equal(expected, SwitcherList.SelectionAfterRemove(removed, count));

    [Fact]
    public void Window_NoTimersThreadsHooks_ClosesOnDeactivate_ActivatesAfterClosingItself()
    {
        var w = Src("UI", "SwitcherWindow.cs");
        Assert.DoesNotContain("DispatcherTimer", w);
        Assert.DoesNotContain("new Thread", w);
        Assert.DoesNotContain("SetWindowsHookEx", w);
        Assert.Contains("Deactivated += (_, _) => CloseNow();", w);
        Assert.Contains("CloseNow();\n        try { _service.Activate(w); }", w); // сначала свой выход, потом чужое окно вперёд
        Assert.Contains("if (_current != null) { _current.Step(false); return; }", w); // повторное сочетание листает
        Assert.Contains("WindowSwitch.InitialIndex(rows.Count)", w);
        Assert.Contains("case Key.Delete:", w);
        Assert.DoesNotContain("Process.Start", w);
    }

    [Fact]
    public void Wired_OnHotkeyEvent()
    {
        Assert.Contains("SwitcherRequested += () => _island.OpenSwitcher(Switcher);", Src(".", "App.xaml.cs"));
        Assert.Contains("SwitcherWindow.Toggle(switcher, _topOffset", Src("UI", "IslandWindow.Switcher.cs"));
    }
}
