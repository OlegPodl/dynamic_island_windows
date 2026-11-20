using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv44uiTests
{
    [Theory]
    [InlineData(HudKind.Volume, true)]
    [InlineData(HudKind.Microphone, false)]
    [InlineData(HudKind.Brightness, false)]
    public void Click_TogglesMute_OnlyForVolume(HudKind k, bool expected) => Assert.Equal(expected, HudView.ClickTogglesMute(k));
}
