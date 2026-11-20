using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv44uiTests
{
    [Fact] public void Volume_Click_TogglesMute() => Assert.True(HudView.ClickTogglesMute(HudKind.Volume));
    [Fact] public void Microphone_Click_DoesNothing() => Assert.False(HudView.ClickTogglesMute(HudKind.Microphone));
    [Fact] public void Brightness_Click_DoesNothing() => Assert.False(HudView.ClickTogglesMute(HudKind.Brightness));
}
