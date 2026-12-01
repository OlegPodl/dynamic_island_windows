using System;
using System.IO;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-81: стендовая копия пишет журнал рядом со своим settings.json, а не в журнал владельца; «show» без пустого fg.</summary>
public class Tv81Tests
{
    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative));

    [Fact]
    public void Bench_LogNextToBenchSettings_NotOwnersLog()
    {
        var bench = Log.PathFor(true);
        var owner = Log.PathFor(false);
        Assert.NotEqual(owner, bench);
        Assert.Equal("log.txt", Path.GetFileName(bench));
        Assert.Equal(Path.GetDirectoryName(AppSettings.PathFor(true)), Path.GetDirectoryName(bench));
        Assert.StartsWith(Path.GetFullPath(Path.GetTempPath()), Path.GetFullPath(bench), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Owner_LogStaysInLocalAppData() =>
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DynamicIsland", "log.txt"),
            Log.PathFor(false));

    [Fact]
    public void DefaultPath_FollowsBenchFlag() => Assert.Equal(Log.PathFor(BenchMode.IsOn), Log.ComputeDefaultPath());

    [Fact]
    public void BenchDir_SharedBySettingsAndWeatherCache()
    {
        Assert.Equal(BenchMode.Dir, Path.GetDirectoryName(AppSettings.PathFor(true)));
        Assert.Equal(BenchMode.Dir, Path.GetDirectoryName(DynamicIsland.Services.WeatherService.CachePathFor(true)));
    }

    [Fact]
    public void FullscreenShowLine_HasNoEmptyForeground()
    {
        var app = File.ReadAllText(RepoFile("App.xaml.cs"));
        Assert.Contains("fullscreen: show (state {p.State})", app);
        Assert.DoesNotContain("fullscreen: show (state {p.State}, fg", app);
    }

    [Fact]
    public void HookProject_LinksBenchMode_ForSharedLog()
    {
        var csproj = File.ReadAllText(RepoFile(Path.Combine("Hook", "DynamicIsland.Hook.csproj")));
        Assert.Contains(@"..\Core\BenchMode.cs", csproj);
    }
}
