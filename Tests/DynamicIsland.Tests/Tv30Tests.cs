using System;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv30Tests
{
    [Theory]
    [InlineData("Chrome_WidgetWin_1", "Picture in picture")]
    [InlineData("Chrome_WidgetWin_1", "Картинка в картинке")]
    [InlineData("Chrome_WidgetWin_1", "  PICTURE IN PICTURE ")]
    [InlineData("MozillaWindowClass", "Picture-in-Picture")]
    [InlineData("MozillaDialogClass", "Картинка в картинке")]
    [InlineData("MozillaDialogClass", "Picture-in-Picture")]
    public void PipWindows_AreRecognised(string cls, string title) => Assert.True(PipWindow.IsPip(cls, title));

    [Theory]
    [InlineData("Chrome_WidgetWin_1", "Picture in picture - how to - YouTube")] // вкладка, не PiP
    [InlineData("Chrome_WidgetWin_1", "YouTube")]
    [InlineData("Notepad", "Picture in picture")]                                // чужой класс
    [InlineData(null, "Picture in picture")]
    [InlineData("Chrome_WidgetWin_1", null)]
    public void NotPip_IsRejected(string? cls, string? title) => Assert.False(PipWindow.IsPip(cls, title));

    [Fact]
    public void OnlyWholeWindowEvents_Count()
    {
        var h = new IntPtr(5);
        Assert.True(PipWindow.IsWindowEvent(h, 0, 0));
        Assert.False(PipWindow.IsWindowEvent(h, -9, 0));  // курсор
        Assert.False(PipWindow.IsWindowEvent(h, 0, 3));   // дочерний элемент
        Assert.False(PipWindow.IsWindowEvent(IntPtr.Zero, 0, 0));
    }

    [Fact]
    public void Fit_KeepsAspect() => Assert.Equal((300, 169), PipWindow.FitWidth(1920, 1080, 300, 400));

    [Fact]
    public void Fit_TallVideo_IsCappedByHeight()
    {
        var (w, h) = PipWindow.FitWidth(1080, 1920, 300, 200);
        Assert.Equal(200, h);
        Assert.Equal(112, w);
    }

    [Theory]
    [InlineData(0, 100, 300, 200)]
    [InlineData(100, 0, 300, 200)]
    [InlineData(-5, 100, 300, 200)]
    [InlineData(100000, 100, 300, 200)]
    [InlineData(100, 100, 0, 200)]
    [InlineData(100, 100, 300, 0)]
    public void Fit_Garbage_GivesNothing(int sw, int sh, int w, int mh) =>
        Assert.Equal((0, 0), PipWindow.FitWidth(sw, sh, w, mh));
}
