using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv166Tests
{
    [Fact] public void CombineLevel_NoSessions_Zero() => Assert.Equal(0f, AppVolumeMatch.CombineLevel(new float[0]));
    [Fact] public void CombineLevel_LoudestSession() => Assert.Equal(0.6f, AppVolumeMatch.CombineLevel(new[] { 0.1f, 0.6f, 0.3f }));
    [Fact] public void CombineLevel_ClampedToOne() => Assert.Equal(1f, AppVolumeMatch.CombineLevel(new[] { 1.7f }));
    [Fact] public void CombineLevel_NegativeIsZero() => Assert.Equal(0f, AppVolumeMatch.CombineLevel(new[] { -0.5f }));
    [Fact] public void CombineLevel_NaNIgnored() => Assert.Equal(0.4f, AppVolumeMatch.CombineLevel(new[] { float.NaN, 0.4f }));
    [Fact] public void CombineLevel_AllNaN_Zero() => Assert.Equal(0f, AppVolumeMatch.CombineLevel(new[] { float.NaN }));
}

public class AttachLineTests
{
    [Fact] public void AttachLine_Ok() => Assert.Equal("volume attach app=ru.yandex.desktop.music ok=True", AppVolumeMatch.AttachLine("ru.yandex.desktop.music", true));
    [Fact] public void AttachLine_Fail() => Assert.Equal("volume attach app=Spotify.exe ok=False", AppVolumeMatch.AttachLine("Spotify.exe", false));
}
