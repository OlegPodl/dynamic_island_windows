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

public class Tv150Tests
{
    private static string Here([System.Runtime.CompilerServices.CallerFilePath] string p = "") => p;
    private static string Src(string dir, string file) =>
        System.IO.File.ReadAllText(System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Here())!, "..", "..", dir, file))).Replace("\r\n", "\n");

    [Fact]
    public void Limits_PagedFiles_TwelveVisible()
    {
        Assert.Equal(12, StartList.VisibleRows);
        Assert.Equal(30, StartList.PageFiles);
        Assert.Equal(5, StartList.LoadMargin);
    }

    [Theory]
    [InlineData(0, 100, false, false, false)]  // у начала длинного списка догрузка не нужна
    [InlineData(94, 100, false, false, false)] // ещё далеко от конца (100-5=95)
    [InlineData(95, 100, false, false, true)]  // подошли к концу — догружаем
    [InlineData(99, 100, false, false, true)]
    [InlineData(99, 100, true, false, false)]  // выдача кончилась
    [InlineData(99, 100, false, true, false)]  // уже грузится
    [InlineData(0, 0, false, false, false)]    // пусто
    [InlineData(0, 3, false, false, true)]     // список короче поля — тоже просим ещё
    public void NeedMore_OnlyNearEnd_WhenNotExhaustedOrLoading(int sel, int count, bool exhausted, bool loading, bool expected)
    {
        Assert.Equal(expected, StartList.NeedMore(sel, count, exhausted, loading));
    }

    [Fact]
    public void Step_NoWrap_StopsAtEdges_WrapGoesRound()
    {
        Assert.Equal(4, StartList.Step(4, 5, +1, wrap: false));
        Assert.Equal(0, StartList.Step(0, 5, -1, wrap: false));
        Assert.Equal(0, StartList.Step(4, 5, +1, wrap: true));
        Assert.Equal(4, StartList.Step(0, 5, -1));
    }

    [Theory]
    [InlineData(0, 0, 50, 0)]    // верх
    [InlineData(11, 0, 50, 0)]   // последняя видимая — окно стоит
    [InlineData(12, 0, 50, 1)]   // шаг вниз за край — окно на строку
    [InlineData(49, 0, 50, 38)]  // круг: с первой на последнюю — окно в конец
    [InlineData(0, 38, 50, 0)]   // круг: с последней на первую — окно наверх
    [InlineData(20, 25, 50, 20)] // выше окна — подтягиваем к верху
    [InlineData(30, 25, 50, 25)] // внутри окна — стоит
    [InlineData(5, 0, 7, 0)]     // меньше окна — прокрутки нет
    [InlineData(5, 99, 50, 5)]   // кривое «первая» — прижимается
    public void FirstVisible_KeepsSelectionInWindow(int selected, int first, int count, int expected)
    {
        int f = StartList.FirstVisible(selected, first, count);
        Assert.Equal(expected, f);
        if (count > StartList.VisibleRows) Assert.InRange(selected, f, f + StartList.VisibleRows - 1);
    }

    [Fact]
    public void Walking_Down_And_Up_Visits_All_Rows_And_Always_Shows_Selection()
    {
        int sel = 0, first = 0, n = 50;
        for (int i = 0; i < n; i++)
        {
            first = StartList.FirstVisible(sel, first, n);
            Assert.InRange(sel, first, first + StartList.VisibleRows - 1);
            sel = StartList.Step(sel, n, +1);
        }
        Assert.Equal(0, sel);
        for (int i = 0; i < n; i++)
        {
            sel = StartList.Step(sel, n, -1);
            first = StartList.FirstVisible(sel, first, n);
            Assert.InRange(sel, first, first + StartList.VisibleRows - 1);
        }
    }

    [Fact]
    public void Build_HasNoCeiling_AppsFirst()
    {
        var apps = Enumerable.Range(0, 20).Select(i => new StartApp("A" + i, "id" + i)).ToList();
        var files = Enumerable.Range(0, 300).Select(i => new StartFile("f" + i, "C:\\f" + i, false)).ToList();
        var r = StartList.Build(apps, files);
        Assert.Equal(320, r.Count);
        Assert.True(r[19].IsApp); Assert.False(r[20].IsApp);
    }

    [Fact]
    public void Window_FixedCellsPool_LoadsMoreOnApproach_CancelledByNewInput()
    {
        var cs = Src("UI", "StartWindow.cs");
        Assert.Equal(100, StartList.DebounceMs);
        var search = cs[cs.IndexOf("private async System.Threading.Tasks.Task SearchAsync")..cs.IndexOf("private async void TryLoadMore")];
        Assert.True(search.IndexOf("Task.Delay(StartList.DebounceMs, cts.Token)") is > 0 && search.IndexOf("Task.Delay(StartList.DebounceMs, cts.Token)") < search.IndexOf("_service.SearchAsync"));
        Assert.Contains("StartList.MaxApps, StartList.PageFiles", cs);
        Assert.Contains("Math.Min(StartList.VisibleRows, _items.Count)", cs);       // ячеек не больше окна — строки только для видимых
        Assert.Contains("StartList.FirstVisible(_selected, _first, _items.Count)", cs);
        Assert.Contains("_service.MoreFilesAsync(last, StartList.PageFiles, cts.Token)", cs); // тот же токен, что у поиска
        Assert.Contains("StartList.NeedMore(_selected, _items.Count, last.Exhausted, _loading)", cs);
        Assert.Contains("ReferenceEquals(_cts, cts)", cs);                            // устаревший ответ не вливается
        Assert.Contains("_last?.Exhausted ?? true", cs);                              // круг только когда всё подгружено
        Assert.Contains("Key.PageDown", cs);
        Assert.Contains("PreviewMouseWheel", cs);
        Assert.DoesNotContain("ScrollViewer", cs);
        var move = cs[cs.IndexOf("private void Move(int delta)")..cs.IndexOf("private void Jump")];
        Assert.Contains("Highlight();", move);
        Assert.DoesNotContain("Paint();", move);
    }

    [Fact]
    public void Service_PagesIndexFromWhereItStopped_StalePageNotAllowedToOpen()
    {
        var svc = Src("Services", "StartService.cs");
        Assert.Contains("MoreFilesAsync(Result prev, int maxFiles", svc);
        Assert.Contains("if (prev.Gen != _gen) return", svc);                   // порция чужого поиска отбрасывается
        Assert.Contains("fresh = page.Files.Where(f => _lastFiles.Add(f.Path)).ToList();", svc); // допускаются к открытию только показанные
        Assert.Contains("if (gen == _gen) { _lastFiles = new HashSet", svc);       // старый поиск не затирает новый
        Assert.Contains("GetItemsAsync((uint)rawStart, want)", svc);              // продолжение выдачи индекса со смещением
        Assert.Contains("_genQuery = query; }", svc);                            // запрос хранится в службе вместе с номером поиска
        Assert.Contains("query = _genQuery;", svc);                              // догрузка берёт его оттуда, не от окна
        Assert.Contains("RawTotalMax = 3000", svc);                              // потолок на запрос
    }
}
