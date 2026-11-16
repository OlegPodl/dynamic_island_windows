using DynamicIsland.Core;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-21: индикатор Claude в медиа-слое и бегущая строка без «зависания» на середине.</summary>
public class AnimationPolicyTests
{
    [Theory]
    [InlineData(ClaudeState.Working, true)]
    [InlineData(ClaudeState.Waiting, true)]
    [InlineData(ClaudeState.Done, true)]
    [InlineData(ClaudeState.None, false)]
    public void ClaudeDot_VisibleWheneverThereIsASession(ClaudeState state, bool visible) =>
        Assert.Equal(visible, AnimationPolicy.ClaudeDotVisible(state));

    [Fact]
    public void ClaudeDot_BlinksInMediaLayer_WhenWorking()
    {
        // Свёрнутый плеер виден, экран включён, Claude работает — кружок рядом с эквалайзером мигает
        Assert.True(AnimationPolicy.ClaudeDotBlinks(ClaudeState.Working, layerVisible: true, dormant: false));
    }

    [Theory]
    [InlineData(ClaudeState.Done, true, false)]     // закончил — горит ровно
    [InlineData(ClaudeState.Waiting, true, false)]  // ждёт — горит ровно
    [InlineData(ClaudeState.Working, false, false)] // слой скрыт — кадры не тратим
    [InlineData(ClaudeState.Working, true, true)]   // сон: экран погас, блокировка, скрыта по Win+Alt+I
    [InlineData(ClaudeState.None, true, false)]
    public void ClaudeDot_DoesNotBlink(ClaudeState state, bool layerVisible, bool dormant) =>
        Assert.False(AnimationPolicy.ClaudeDotBlinks(state, layerVisible, dormant));

    [Fact]
    public void ClaudeBlink_NeverFadesBelowVisible() =>
        Assert.InRange(AnimationPolicy.ClaudeBlinkMinOpacity, 0.3, 0.6);

    [Theory]
    [InlineData(true, false, true)]   // свёрнутый плеер виден — крутится, без лимита проходов
    [InlineData(true, true, false)]   // сон — стоит
    [InlineData(false, false, false)] // другой слой — стоит
    public void Marquee_Runs_OnlyWhenVisibleAndAwake(bool mediaVisible, bool dormant, bool runs) =>
        Assert.Equal(runs, AnimationPolicy.MarqueeRuns(mediaVisible, dormant));

    [Fact]
    public void Marquee_Stop_ReturnsToStart() =>
        Assert.Equal(0, AnimationPolicy.MarqueeStoppedOffset);
}
