using System;
using System.IO;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv169UsageTests
{
    private static string Tmp() => Path.Combine(Path.GetTempPath(), "usage-test-" + Guid.NewGuid().ToString("N"), "usage.json");

    [Theory]
    [InlineData("tile:Screenshot", "tile:screenshot")]
    [InlineData("hotkey:media", "hotkey:media")]
    [InlineData("привет", null)]                 // чужой/свободный текст — не считаем
    [InlineData("a b", null)]
    [InlineData("", null)]
    public void Clean_OnlySafeKeys(string key, string? expected) => Assert.Equal(expected, UsageCounter.Clean(key));

    [Fact]
    public void Hit_CountsAndFlushes_AndReloads()
    {
        var p = Tmp();
        using (var u = new UsageCounter(p, () => true))
        {
            u.Hit("tile:load"); u.Hit("tile:load"); u.Hit("hotkey:pill");
            Assert.Equal(2, u.Snapshot()["tile:load"]);
            Assert.False(File.Exists(p));        // до сброса ничего не пишется
            u.Flush();
        }
        Assert.True(File.Exists(p));
        var text = File.ReadAllText(p);
        Assert.DoesNotContain("привет", text);
        var again = new UsageCounter(p, () => true);
        Assert.Equal(2, again.Snapshot()["tile:load"]);
        again.Dispose();
    }

    [Fact]
    public void Disabled_CountsNothing_AndWritesNothing()
    {
        var p = Tmp();
        using var u = new UsageCounter(p, () => false);
        u.Hit("tile:load");
        u.Flush();
        Assert.Empty(u.Snapshot());
        Assert.False(File.Exists(p));
    }

    [Fact]
    public void KeyCount_IsCapped()
    {
        using var u = new UsageCounter(Tmp(), () => true);
        for (int i = 0; i < UsageCounter.MaxKeys + 20; i++) u.Hit("k" + i);
        Assert.Equal(UsageCounter.MaxKeys, u.Snapshot().Count);
    }

    [Fact]
    public void Clear_RemovesFile_AndNothingIsWrittenAfter()
    {
        var p = Tmp();
        using var u = new UsageCounter(p, () => true);
        u.Hit("tile:load"); u.Flush();
        Assert.True(File.Exists(p));
        u.Clear();
        Assert.False(File.Exists(p));
        Assert.Empty(u.Snapshot());
        u.Flush();                                   // ничего не дописывается
        Assert.False(File.Exists(p));
    }

    [Fact]
    public void ConcurrentFlushAndHit_NoCorruption_NoTmpLeft()
    {
        var p = Tmp();
        using var u = new UsageCounter(p, () => true);
        var tasks = new System.Threading.Tasks.Task[4];
        for (int t = 0; t < tasks.Length; t++)
            tasks[t] = System.Threading.Tasks.Task.Run(() => { for (int i = 0; i < 200; i++) { u.Hit("tile:load"); u.Flush(); } });
        System.Threading.Tasks.Task.WaitAll(tasks);
        u.Flush();
        Assert.False(File.Exists(p + ".tmp"));
        var back = System.Text.Json.JsonSerializer.Deserialize<System.Collections.Generic.Dictionary<string, int>>(File.ReadAllText(p))!;
        Assert.Equal(800, back["tile:load"]);
    }

    [Fact]
    public void Startup_DisabledSetting_DeletesOldFile_AndStaleTmp()
    {
        var p = Tmp();
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, "{\"tile:load\":5}");
        File.WriteAllText(p + ".tmp", "x");
        using (var u = new UsageCounter(p, () => false)) { }
        Assert.False(File.Exists(p));
        Assert.False(File.Exists(p + ".tmp"));
    }

    [Fact]
    public void Startup_Enabled_RemovesStaleTmp_KeepsCounts()
    {
        var p = Tmp();
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, "{\"tile:load\":5}");
        File.WriteAllText(p + ".tmp", "x");
        using var u = new UsageCounter(p, () => true);
        Assert.False(File.Exists(p + ".tmp"));
        Assert.Equal(5, u.Snapshot()["tile:load"]);
    }
}
