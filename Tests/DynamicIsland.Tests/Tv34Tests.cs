using System.IO;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv34Tests
{
    [Fact]
    public void Parked_RecognisedOnlyFarOffscreen()
    {
        Assert.True(PipWindow.IsParked(PipWindow.ParkCoord, PipWindow.ParkCoord));
        Assert.False(PipWindow.IsParked(-1900, 100));      // второй монитор слева — не «спрятан»
        Assert.False(PipWindow.IsParked(-32000, 100));     // только по одной оси — не наша парковка
        Assert.False(PipWindow.IsParked(1531, 803));
    }

    [Fact]
    public void Restore_KeepsSavedPlaceIfOnScreen() =>
        Assert.Equal((1531, 803), PipWindow.RestorePoint((1531, 803), 366, 206, 0, 0, 1920, 1040));

    [Theory]
    [InlineData(-32000, -32000)] // сохранили уже спрятанное
    [InlineData(4000, 300)]      // монитор отключили
    [InlineData(1910, 300)]      // торчит одним краем
    public void Restore_FallsBackToCornerWhenSavedIsGone(int x, int y) =>
        Assert.Equal((1920 - 366 - 16, 1040 - 206 - 16), PipWindow.RestorePoint((x, y), 366, 206, 0, 0, 1920, 1040));

    [Fact]
    public void Restore_NoSaved_GoesToCorner() =>
        Assert.Equal((1538, 818), PipWindow.RestorePoint(null, 366, 206, 0, 0, 1920, 1040));

    [Fact]
    public void BackToTabButton_ByClassName()
    {
        Assert.True(PipWindow.IsBackToTabButton("OverlayWindowBackToTabButton"));
        Assert.False(PipWindow.IsBackToTabButton("CloseImageButton"));
        Assert.False(PipWindow.IsBackToTabButton(null));
        Assert.True(PipWindow.IsBackToTabButton("control-item control-button", "unpip")); // Firefox
        Assert.False(PipWindow.IsBackToTabButton("control-item control-button", "close"));
    }

    [Fact] // wiring: прятать — именно за экран, а не SW_HIDE (миниатюра у скрытого окна пустая — замер Chrome)
    public void Watcher_ParksOffscreen_NotHides()
    {
        var src = File.ReadAllText(Path.Combine(Root(), "Services", "PipWatcher.cs"));
        Assert.Contains("PipWindow.ParkCoord, PipWindow.ParkCoord", src);
        Assert.DoesNotContain("ShowWindow", src);
        Assert.Contains("if (IsHidden) Show();", src); // при выходе окно возвращается
    }

    private static string Root()
    {
        var d = new DirectoryInfo(System.AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "DynamicIsland.csproj"))) d = d.Parent;
        return d!.FullName;
    }
}
