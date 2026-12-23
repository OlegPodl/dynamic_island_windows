using System;
using System.Linq;
using System.Reflection;
using DynamicIsland.Core;
using DynamicIsland.Interop;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv118Tests
{
    [Fact]
    public void PipReturn_NeverTouchesUserCursor()
    {
        var names = typeof(PipReturn).GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Select(m => m.Name).ToArray();
        foreach (var bad in new[] { "SetCursorPos", "SendInput", "mouse_event", "SetPhysicalCursorPos", "ClipCursor" })
            Assert.DoesNotContain(bad, names);
    }

    [Fact]
    public void Hover_Center_AndStepWiggle()
    {
        Assert.Equal((IntPtr)((50 << 16) | 100), PipWindow.HoverLParam(200, 100, 0));
        Assert.Equal((IntPtr)((50 << 16) | 101), PipWindow.HoverLParam(200, 100, 1));
        Assert.Equal((IntPtr)((1 << 16) | 1), PipWindow.HoverLParam(0, 0, 0));
    }
}
