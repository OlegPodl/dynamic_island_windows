using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv103uiTests
{
    [Fact] public void OpenedKeepsNormalHint() => Assert.Equal(LogOpenHint.Normal, LogOpenHint.Text(true));
    [Fact] public void FailedShowsShortHint()
    {
        Assert.Equal(LogOpenHint.Failed, LogOpenHint.Text(false));
        Assert.NotEqual(LogOpenHint.Normal, LogOpenHint.Failed);
    }
}
