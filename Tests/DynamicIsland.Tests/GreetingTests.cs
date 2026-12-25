using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class GreetingTests
{
    [Theory]
    [InlineData(0, "Доброй ночи")]
    [InlineData(4, "Доброй ночи")]
    [InlineData(5, "Доброе утро")]
    [InlineData(11, "Доброе утро")]
    [InlineData(12, "Добрый день")]
    [InlineData(17, "Добрый день")]
    [InlineData(18, "Добрый вечер")]
    [InlineData(22, "Добрый вечер")]
    [InlineData(23, "Доброй ночи")]
    public void For_HourBoundaries(int h, string expected) => Assert.Equal(expected, Greeting.For(h));
}
