using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using DynamicIsland.Interop;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class WindowSwitchTests
{
    private const uint Self = 100;
    private static WindowFacts F(bool visible = true, bool cloaked = false, long ex = 0, bool owner = false, string title = "Doc", string cls = "Notepad", uint pid = 200)
        => new(visible, cloaked, ex, owner, title, cls, pid);

    [Fact] public void Normal_IsSwitchable() => Assert.True(WindowSwitch.IsSwitchable(F(), Self));
    [Fact] public void Hidden_IsNot() => Assert.False(WindowSwitch.IsSwitchable(F(visible: false), Self));
    [Fact] public void Cloaked_IsNot() => Assert.False(WindowSwitch.IsSwitchable(F(cloaked: true), Self));
    [Fact] public void OwnWindow_IsNot() => Assert.False(WindowSwitch.IsSwitchable(F(pid: Self), Self));
    [Fact] public void NoPid_IsNot() => Assert.False(WindowSwitch.IsSwitchable(F(pid: 0), Self));
    [Fact] public void NoTitle_IsNot() { Assert.False(WindowSwitch.IsSwitchable(F(title: ""), Self)); Assert.False(WindowSwitch.IsSwitchable(F(title: "  "), Self)); }
    [Theory] [InlineData("Progman")] [InlineData("WorkerW")] [InlineData("Shell_TrayWnd")] [InlineData("Shell_SecondaryTrayWnd")]
    public void ShellWindows_AreNot(string cls) => Assert.False(WindowSwitch.IsSwitchable(F(cls: cls), Self));
    [Fact] public void ToolWindow_IsNot() => Assert.False(WindowSwitch.IsSwitchable(F(ex: WindowSwitch.WsExToolWindow), Self));
    [Fact] public void ToolWindow_WithAppWindow_Is() => Assert.True(WindowSwitch.IsSwitchable(F(ex: WindowSwitch.WsExToolWindow | WindowSwitch.WsExAppWindow), Self));
    [Fact] public void NoActivate_IsNot() => Assert.False(WindowSwitch.IsSwitchable(F(ex: WindowSwitch.WsExNoActivate), Self));
    [Fact] public void Owned_IsNot() => Assert.False(WindowSwitch.IsSwitchable(F(owner: true), Self));
    [Fact] public void Owned_WithAppWindow_Is() => Assert.True(WindowSwitch.IsSwitchable(F(owner: true, ex: WindowSwitch.WsExAppWindow), Self));

    [Theory] [InlineData(0, 0)] [InlineData(1, 0)] [InlineData(2, 1)] [InlineData(5, 1)]
    public void InitialIndex(int count, int expected) => Assert.Equal(expected, WindowSwitch.InitialIndex(count));

    [Theory]
    [InlineData(0, 3, false, 1)] [InlineData(2, 3, false, 0)] [InlineData(0, 3, true, 2)] [InlineData(1, 3, true, 0)]
    [InlineData(0, 1, false, 0)] [InlineData(0, 0, false, -1)] [InlineData(9, 3, false, 0)] [InlineData(-4, 3, true, 2)]
    public void Move(int cur, int count, bool back, int expected) => Assert.Equal(expected, WindowSwitch.Move(cur, count, back));

    [Fact] public void CleanTitle_StripsInvisible_AndCaps()
    {
        Assert.Equal("evil.exe", WindowSwitch.CleanTitle("evil\u202E.exe".Replace("\u202E", "")));
        Assert.DoesNotContain('\u202E', WindowSwitch.CleanTitle("a\u202Eb"));
        Assert.True(WindowSwitch.CleanTitle(new string('x', 5000)).Length <= WindowSwitch.MaxTitle);
    }

    [Fact]
    public void Snapshot_IsFilteredAndBounded()
    {
        var all = WindowList.Snapshot();
        Assert.True(all.Count <= WindowSwitch.MaxWindows);
        Assert.DoesNotContain(all, w => w.Pid == (uint)Environment.ProcessId);
        Assert.All(all, w => { Assert.NotEmpty(w.Title); Assert.True(w.Handle != 0); });
    }

    [Fact] public void Activate_And_Close_RefuseDeadWindow()
    {
        var dead = new SwitchWindow(0x7FFFFFF0, 1, "x", "x", null, false, false);
        Assert.False(WindowList.Activate(dead));
        Assert.False(WindowList.Close(dead));
    }

    [Fact] public void Activate_And_Close_RefuseWindowOfOtherProcess_PidMismatch()
    {
        var real = WindowList.Snapshot().FirstOrDefault();
        if (real == null) return; // нет окон (сервер сборки без рабочего стола)
        var forged = real with { Pid = real.Pid + 1 };
        Assert.False(WindowList.Verify(forged));
        Assert.False(WindowList.Activate(forged));
        Assert.False(WindowList.Close(forged));
    }

    [Fact] public void Defaults_SwitcherHotkey_IsValid_AndDistinct()
    {
        var g = HotkeyGesture.Parse(new AppSettings().SwitcherHotkey);
        Assert.NotNull(g);
        Assert.NotEqual(HotkeyGesture.Default, g);
        Assert.NotEqual(HotkeyGesture.ScreenTextDefault, g);
        Assert.NotEqual(HotkeyGesture.MicMuteDefault, g);
        Assert.NotEqual(GlobalHotkey.ToggleId, GlobalHotkey.SwitcherId);
    }

    private static string Src(string rel, [CallerFilePath] string here = "") => File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", rel)));

    [Fact] public void NoKeyboardHook_NoPolling_AsyncRestore()
    {
        var w = Src("Interop/WindowList.cs") + Src("Services/SwitcherService.cs");
        Assert.DoesNotContain("SetWindowsHookEx", w);
        Assert.DoesNotContain("DispatcherTimer", w);
        Assert.Contains("ShowWindowAsync", w);
        Assert.DoesNotContain("SetCursorPos", w);
    }

    [Fact] public void Enumeration_StopsAtCap() => Assert.Contains("return list.Count < WindowSwitch.MaxWindows;", Src("Interop/WindowList.cs"));

    [Fact] public void Activate_And_Close_VerifyFirst()
    {
        var w = Src("Interop/WindowList.cs");
        foreach (var name in new[] { "public static bool Activate", "public static bool Close" })
        {
            var body = w[w.IndexOf(name, StringComparison.Ordinal)..];
            body = body[..body.IndexOf('}')];
            Assert.Contains("Verify(w)", body);
        }
    }
}
