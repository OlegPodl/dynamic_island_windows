using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv173TrackToastTests
{
    [Fact]
    public void SameTrack_OnRepeatedSnapshots_ToastOnlyOnce()
    {
        var t = new TrackToastTracker();
        Assert.True(t.IsNew("Song", "Artist", true));
        for (int i = 0; i < 5; i++) Assert.False(t.IsNew("Song", "Artist", true));
        Assert.Equal(5, t.Skipped);
    }

    [Fact]
    public void Flapping_NullEmptyOrPaused_IsNotATrackChange()
    {
        var t = new TrackToastTracker();
        Assert.True(t.IsNew("Song", "Artist", true));
        Assert.False(t.IsNew(null, null, true));        // снимок мигнул пустым
        Assert.False(t.IsNew("", "Artist", true));
        Assert.False(t.IsNew("Song", "Artist", false)); // пауза
        Assert.False(t.IsNew("Song", "Artist", true));  // вернулся тот же трек — тоста нет
    }

    [Fact]
    public void DifferentTrack_ShowsAgain_AndBackToFirstToo()
    {
        var t = new TrackToastTracker();
        Assert.True(t.IsNew("A", "x", true));
        Assert.True(t.IsNew("B", "x", true));
        Assert.True(t.IsNew("A", "x", true));
        Assert.True(t.IsNew("A", "y", true));           // другой артист — другой трек
        Assert.Equal(0, t.Skipped);
    }

    [Fact]
    public void NullArtist_SameAsEmpty_AndTrimmed()
    {
        var t = new TrackToastTracker();
        Assert.True(t.IsNew(" Song ", null, true));
        Assert.False(t.IsNew("Song", "", true));
    }

    [Fact]
    public void PartialPropertiesAtStart_ArtistFilledLater_IsNotANewTrack()
    {
        var t = new TrackToastTracker();
        Assert.True(t.IsNew("Song", "", true));          // на старте артист ещё не пришёл
        Assert.False(t.IsNew("Song", "Artist", true));   // пришёл — тот же трек
        Assert.False(t.IsNew("Song", "", true));         // снова неполный — всё равно тот же
        Assert.True(t.IsNew("Song", "Other", true));     // другой артист у того же названия — другой трек
        Assert.True(t.IsNew("Other song", "Other", true));
    }

    [Fact]
    public void WindowUsesTracker_NotPrevSnapshotCompare()
    {
        var d = new System.IO.DirectoryInfo(System.AppContext.BaseDirectory);
        while (d != null && !System.IO.File.Exists(System.IO.Path.Combine(d.FullName, "DynamicIsland.csproj"))) d = d.Parent;
        var s = System.IO.File.ReadAllText(System.IO.Path.Combine(d!.FullName, "UI", "IslandWindow.xaml.cs"));
        Assert.Contains("_trackToast.IsNew(snap?.Title, snap?.Artist,", s);
        Assert.DoesNotContain("prev == null || prev.TrackKey != snap.TrackKey", s);
    }
}
