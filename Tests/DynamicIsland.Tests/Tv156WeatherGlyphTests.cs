using System;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv156WeatherGlyphTests
{
    [Fact]
    public void EveryKind_DayAndNight_HasRealIcon_NotBlockOrShadeSymbol()
    {
        foreach (WeatherKind k in Enum.GetValues<WeatherKind>())
            foreach (bool day in new[] { true, false })
            {
                var g = WeatherView.Glyph(k, day);
                Assert.False(string.IsNullOrEmpty(g));
                foreach (char c in g)
                    // блоки/штриховка (▒ и т.п.) выглядят как «сломанный значок»
                    Assert.False(c >= '\u2580' && c <= '\u25FF', $"{k}/{day}: U+{(int)c:X4}");
            }
        Assert.Equal("≋", WeatherView.Glyph(WeatherKind.Fog, false));
    }
}
