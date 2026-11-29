using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-61: «Скриншот области» в меню трея = Win+Shift+S через системную вырезку.</summary>
public class Tv61Tests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
    private static string Src(params string[] p) => File.ReadAllText(Path.Combine(p.Prepend(Root()).ToArray()));

    [Fact]
    public void StartInfo_IsSystemScreenClipViaShell()
    {
        var psi = ScreenClip.StartInfo();
        Assert.Equal("ms-screenclip:", psi.FileName);
        Assert.True(psi.UseShellExecute);
        Assert.Equal("", psi.Arguments);
    }

    [Fact]
    public void Start_PassesStartInfo_ReturnsTrue()
    {
        ProcessStartInfo? got = null;
        Assert.True(ScreenClip.Start(p => { got = p; return null; }));
        Assert.Equal("ms-screenclip:", got!.FileName);
    }

    [Fact]
    public void Start_LaunchFailure_DoesNotThrow_ReturnsFalse()
    {
        Assert.False(ScreenClip.Start(_ => throw new Win32Exception(2)));
        Assert.False(ScreenClip.Start(_ => throw new InvalidOperationException("x")));
    }

    [Fact]
    public void Tray_HasItem_ClosesMenuBeforeClip()
    {
        var s = Src("Services", "TrayService.cs");
        int item = s.IndexOf("\"Скриншот области\"", StringComparison.Ordinal);
        Assert.True(item > 0);
        int close = s.IndexOf("menu.Close()", item, StringComparison.Ordinal);
        int clip = s.IndexOf("menu.BeginInvoke(() => ScreenClip.Start())", item, StringComparison.Ordinal);
        Assert.True(close > item && clip > close, "меню закрывается до запуска вырезки, вырезка — отложенным сообщением");
    }

    [Fact]
    public void NoOwnCapture()
    {
        var s = Src("Services", "ScreenClip.cs");
        Assert.DoesNotContain("CopyFromScreen", s);
        Assert.DoesNotContain("BitBlt", s);
        Assert.DoesNotContain("Timer", s);
    }
}
