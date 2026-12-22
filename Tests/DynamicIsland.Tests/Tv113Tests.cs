using System;
using System.IO;
using System.Runtime.CompilerServices;
using DynamicIsland.Interop;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv113ImagePathTests
{
    private static DriveType Fixed(string _) => DriveType.Fixed;
    private static DriveType Net(string _) => DriveType.Network;

    [Theory]
    [InlineData(@"\\evil\share\game.exe")]
    [InlineData(@"\\?\UNC\evil\share\game.exe")]
    public void UncPath_IsNotOpened_NameFromFileName(string path)
    {
        int calls = 0;
        var name = FullscreenState.NameFromImage(path, _ => { calls++; return "Описание"; }, Fixed);
        Assert.Equal(0, calls);
        Assert.Equal("game", name);
    }

    [Fact]
    public void NetworkDrive_IsNotOpened()
    {
        int calls = 0;
        Assert.Equal("g", FullscreenState.NameFromImage(@"Z:\g.exe", _ => { calls++; return "D"; }, Net));
        Assert.Equal(0, calls);
    }

    [Fact]
    public void LocalPath_UsesDescription()
        => Assert.Equal("Моя игра", FullscreenState.NameFromImage(@"C:\g\g.exe", _ => "Моя игра", Fixed));

    [Fact]
    public void LocalPath_NoDescription_UsesFileName()
        => Assert.Equal("g", FullscreenState.NameFromImage(@"C:\g\g.exe", _ => " ", Fixed));

    [Fact]
    public void DescriptionThrows_UsesFileName()
        => Assert.Equal("g", FullscreenState.NameFromImage(@"C:\g\g.exe", _ => throw new IOException(), Fixed));

    [Fact]
    public void ImagePath_OfOwnProcess_MatchesRealExe()
    {
        var p = FullscreenState.ImagePath(Environment.ProcessId);
        Assert.NotNull(p);
        Assert.True(File.Exists(p));
        Assert.Null(FullscreenState.ImagePath(0));
    }

    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative));

    [Fact]
    public void NoMainModule_InGameCode()
    {
        foreach (var f in new[] { "Interop/FullscreenState.cs", "Interop/GameDetector.cs", "Services/AppLauncher.cs" })
        {
            var src = File.ReadAllText(RepoFile(f));
            Assert.DoesNotContain(".MainModule", src.Replace("Process.MainModule: тот", ""));
        }
    }
}
