using System.Collections.Generic;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv111GameRulesTests
{
    private const int Busy = FullscreenRules.Busy, D3D = FullscreenRules.D3DFullScreen;
    private static readonly string[] Dx11 = { "d3d11.dll", "dxgi.dll", "kernel32.dll" };

    private static bool G(int state, string? exe, params string[] mods) => GameRules.IsGame(state, exe, () => mods);

    [Theory]
    [InlineData(@"C:\Program Files\Google\Chrome\Application\chrome.exe")]
    [InlineData(@"C:\Program Files\VideoLAN\VLC\vlc.exe")]
    [InlineData(@"C:\Program Files\MPC-HC\mpc-hc64.exe")]
    [InlineData(@"C:\Program Files\Microsoft Office\root\Office16\POWERPNT.EXE")]
    [InlineData(@"C:\Users\u\AppData\Local\Programs\Microsoft VS Code\Code.exe")]
    [InlineData(@"C:\Windows\System32\mstsc.exe")]
    public void KnownNonGames_AreNotGames_EvenWithD3D(string exe)
    {
        Assert.False(G(Busy, exe, "vulkan-1.dll", "d3d12.dll"));
        Assert.False(G(D3D, exe));
    }

    [Fact] public void ElectronApp_WithD3d12_IsNotGame() =>
        Assert.False(G(Busy, @"C:\Users\u\AppData\Local\SomeApp\app.exe", "d3d12.dll", "libEGL.dll", "libGLESv2.dll", "ffmpeg.dll"));

    [Fact] public void UnknownExe_WithDx11Only_IsNotGame() => Assert.False(G(Busy, @"C:\Tools\viewer.exe", Dx11));
    [Fact] public void UnknownExe_NoModules_IsNotGame() => Assert.False(G(Busy, @"C:\Tools\viewer.exe"));
    [Fact] public void ModulesUnavailable_IsNotGame() => Assert.False(GameRules.IsGame(Busy, @"C:\Tools\viewer.exe", () => null));
    [Fact] public void ModulesThrow_IsNotGame() => Assert.False(GameRules.IsGame(Busy, @"C:\Tools\viewer.exe", () => throw new System.Exception()));

    [Fact] public void D3DFullscreen_IsGame() => Assert.True(G(D3D, @"C:\Tools\unknown.exe"));
    [Fact] public void SteamFolder_IsGame() => Assert.True(G(Busy, @"D:\SteamLibrary\steamapps\common\Game\game.exe"));
    [Fact] public void UnrealShipping_IsGame() => Assert.True(G(Busy, @"D:\X\Binaries\Win64\Foo-Win64-Shipping.exe"));
    [Fact] public void Vulkan_IsGame() => Assert.True(G(Busy, @"C:\Games\foo.exe", "vulkan-1.dll"));
    [Fact] public void D3D12_IsGame() => Assert.True(G(Busy, @"C:\Games\foo.exe", "D3D12.dll"));
    [Fact] public void SteamApi_WithDx11_IsGame() => Assert.True(G(Busy, @"C:\Games\foo.exe", "d3d11.dll", "steam_api64.dll"));
    [Fact] public void Unity_IsGame() => Assert.True(G(Busy, @"C:\Games\foo.exe", "UnityPlayer.dll"));

    [Fact]
    public void Modules_AreNotEnumerated_WhenNameDecides()
    {
        int calls = 0;
        GameRules.IsGame(Busy, @"C:\x\vlc.exe", () => { calls++; return new string[0]; });
        GameRules.IsGame(D3D, @"C:\x\unknown.exe", () => { calls++; return new string[0]; });
        GameRules.IsGame(Busy, @"D:\steamapps\common\g\g.exe", () => { calls++; return new string[0]; });
        Assert.Equal(0, calls);
    }
}
