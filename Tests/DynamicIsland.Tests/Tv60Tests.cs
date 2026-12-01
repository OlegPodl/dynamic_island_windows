using System.IO;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-60: в полноэкранном прячется пилюля, а не уведомления; ручное скрытие и авто-скрытие не путаются.</summary>
public class Tv60Tests
{
    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative));

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(false, true, false, true)]   // полноэкранное — скрыта
    [InlineData(false, true, true, false)]   // уведомление в полноэкранном — видна
    [InlineData(true, false, false, true)]   // Alt+I
    [InlineData(true, true, true, true)]     // ручное скрытие сильнее уведомления
    [InlineData(true, false, true, true)]
    public void WindowHidden(bool user, bool auto, bool notifying, bool expected) =>
        Assert.Equal(expected, PillVisibility.WindowHidden(user, auto, notifying));

    [Fact]
    public void Notifications_AreNoLongerSuppressedByFullscreen()
    {
        var app = File.ReadAllText(RepoFile("App.xaml.cs"));
        Assert.DoesNotContain("Queue.Suppress", app);
        Assert.Contains("_island.SetAutoHidden(hide);", app); // TV-77: решение — замер + подавление миганий
    }

    [Fact]
    public void Window_SeparatesAutoAndUserHide_AndReHidesAfterNotification()
    {
        var w = File.ReadAllText(RepoFile(Path.Combine("UI", "IslandWindow.xaml.cs")));
        Assert.Contains("public void SetAutoHidden(bool hidden)", w);
        Assert.Contains("if (_userHidden) return;", w);
        Assert.Contains("if (AutoActive && !_userHidden)", w);
        Assert.Contains("if (_autoHidden && !IsVisible) ShowWindowCore();", w);
    }

    [Fact]
    public void AltI_InFullscreen_ShowsPillFirst_AndOverrideEndsOnExit()
    {
        var app = File.ReadAllText(RepoFile("App.xaml.cs"));
        Assert.Contains("ManualShowInFullscreen() == true", app);
        var w = File.ReadAllText(RepoFile(Path.Combine("UI", "IslandWindow.xaml.cs")));
        Assert.Contains("private bool AutoActive => _autoHidden && !_autoShown;", w);
        Assert.Contains("if (!hidden) _autoShown = false;", w);
        Assert.Contains("if (!AutoActive || _userHidden) return false;", w);
    }
}
