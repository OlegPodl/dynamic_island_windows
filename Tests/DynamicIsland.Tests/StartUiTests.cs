using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class StartUiTests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Src(string dir, string file) =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", dir, file))).Replace("\r\n", "\n");

    private static StartApp A(string n) => new(n, "id-" + n);
    private static StartFile F(string n, bool dir = false) => new(n, @"C:\x\" + n, dir);

    [Fact]
    public void Build_AppsFirstThenFiles_Capped()
    {
        var r = StartList.Build(new[] { A("a1"), A("a2") }, new[] { F("f1"), F("d1", true) }, 3);
        Assert.Equal(new[] { "a1", "a2", "f1" }, r.Select(e => e.Title));
        Assert.True(r[0].IsApp);
        Assert.False(r[2].IsApp);
    }

    [Fact]
    public void Build_SubtitleAndKinds()
    {
        var r = StartList.Build(new[] { A("a") }, new[] { F("f"), F("d", true) });
        Assert.Equal("Приложение", r[0].Sub);
        Assert.Equal(@"C:\x\f", r[1].Sub);
        Assert.Equal(@"Папка · C:\x\d", r[2].Sub);
        Assert.True(r[2].IsFolder);
        Assert.NotNull(r[0].App); Assert.Null(r[0].File);
        Assert.NotNull(r[1].File); Assert.Null(r[1].App);
    }

    [Fact]
    public void Build_Empty_AndNonPositiveMax()
    {
        Assert.Empty(StartList.Build(new StartApp[0], new StartFile[0]));
        Assert.Empty(StartList.Build(new[] { A("a") }, new StartFile[0], 0));
        Assert.Empty(StartList.Build(new[] { A("a") }, new StartFile[0], -5));
    }

    [Theory]
    [InlineData(0, 3, 1, 1)]
    [InlineData(2, 3, 1, 0)]   // по кругу вперёд
    [InlineData(0, 3, -1, 2)]  // по кругу назад
    [InlineData(5, 3, 1, 0)]   // индекс вне диапазона прижимается
    [InlineData(0, 0, 1, -1)]  // пусто
    [InlineData(0, 1, 1, 0)]
    public void Step_Wraps(int cur, int count, int delta, int expected) => Assert.Equal(expected, StartList.Step(cur, count, delta));

    [Fact]
    public void Window_IsEventDriven_NoTimersNoResidentThreads_ClosesOnDeactivate()
    {
        var w = Src("UI", "StartWindow.cs");
        Assert.DoesNotContain("DispatcherTimer", w);
        Assert.DoesNotContain("new Thread", w);
        Assert.Contains("Deactivated += (_, _) => CloseNow();", w);
        Assert.Contains("case Key.Escape:", w);
        Assert.Contains("_cts?.Cancel();", w);                       // новый ввод отменяет прошлый поиск
        Assert.Contains("if (_current != null) { _current.CloseNow(); return; }", w); // повтор сочетания закрывает
        // само окно ничего не запускает напрямую — только через проверяющий сервис
        Assert.Contains("_service.Launch(e.App)", w);
        Assert.Contains("_service.OpenFile(e.File)", w);
        Assert.DoesNotContain("Process.Start", w);
    }

    [Fact]
    public void Wired_OnHotkeyEvent_ThroughIslandWindow()
    {
        Assert.Contains("StartRequested += () => _island.OpenStart(Start);", Src(".", "App.xaml.cs"));
        Assert.Contains("StartWindow.Toggle(start, _topOffset", Src("UI", "IslandWindow.Start.cs"));
    }
}
