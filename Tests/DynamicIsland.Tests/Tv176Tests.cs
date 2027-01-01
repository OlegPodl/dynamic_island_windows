using System.IO;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv176Tests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Src(string dir, string file) =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", dir, file))).Replace("\r\n", "\n");

    [Fact]
    public void Cache_OnePerWindow_MaxSixteen_EvictsOldest()
    {
        var c = new SnapshotCache<string>();
        c.Put(1, "a"); c.Put(1, "b");
        Assert.Equal(1, c.Count); Assert.Equal("b", c.Get(1));
        for (long i = 2; i <= 20; i++) c.Put(i, "x");
        Assert.Equal(SnapshotCache<string>.Max, c.Count);
        Assert.Null(c.Get(1)); Assert.NotNull(c.Get(20));
    }

    [Fact]
    public void Cache_RemoveAndPrune()
    {
        var c = new SnapshotCache<string>();
        c.Put(1, "a"); c.Put(2, "b"); c.Put(3, "c");
        c.Remove(2); Assert.Null(c.Get(2));
        c.Prune(h => h == 3); Assert.Null(c.Get(1)); Assert.Equal("c", c.Get(3));
    }

    [Fact]
    public void IsBlank_SingleColorOrTiny_True_RealImage_False()
    {
        Assert.True(SnapshotCache<string>.IsBlank(new byte[4096]));
        Assert.True(SnapshotCache<string>.IsBlank(new byte[4]));
        var img = new byte[4096]; for (int i = 0; i < img.Length; i++) img[i] = (byte)(i / 4);
        Assert.False(SnapshotCache<string>.IsBlank(img));
    }

    [Fact]
    public void Wiring_SnapshotOnMinimizeStart_UsedForMinimizedSlot_StoppedOnClose()
    {
        var m = Src("Interop", "MinimizeSnapshots.cs");
        Assert.Contains("EVENT_SYSTEM_FOREGROUND = 0x0003", m);
        Assert.DoesNotContain("MINIMIZESTART", m);   // к этому событию окно уже свёрнуто и снимок пуст
        Assert.Contains("IsIconic((IntPtr)h)", m);
        Assert.Contains("Cache.Remove((long)hwnd)", m);
        Assert.Contains("DispatcherTimer", m); Assert.Contains("MinAgeMs", m);
        Assert.Contains("IsBlank(buf)", m);
        Assert.Contains("sw > 4096", m); Assert.Contains("IsHungAppWindow", m); Assert.Contains("GetWindowDisplayAffinity", m); Assert.Contains("pid != e.Pid", m);
        Assert.Contains("UnhookWinEvent", m);
        Assert.Contains("MinimizeSnapshots.Start();", Src("UI", "IslandWindow.xaml.cs"));
        Assert.Contains("if (l) Dispatcher.BeginInvoke(new Action(MinimizeSnapshots.Clear));", Src("UI", "IslandWindow.xaml.cs"));
        Assert.Contains("public static void Clear() { _timer?.Stop(); _timer = null; _lastHandle = 0; Cache.Clear(); }", m);
        Assert.Contains("MinimizeSnapshots.Stop();", Src("UI", "IslandWindow.xaml.cs"));
        Assert.Contains("MinimizeSnapshots.Get(r.Window.Handle)", Src("UI", "SwitcherWindow.cs"));
    }
}
