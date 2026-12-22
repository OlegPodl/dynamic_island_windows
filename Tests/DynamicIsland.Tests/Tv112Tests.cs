using System;
using System.Linq;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv112LogOneLineTests
{
    [Theory]
    [InlineData("a\nb")]
    [InlineData("a\r\nb")]
    [InlineData("a\rb")]
    [InlineData("a\u2028b")]
    [InlineData("a\u2029b")]
    [InlineData("a\u0085b")]
    [InlineData("a\u0000b")]
    [InlineData("a\u202Eb")]
    public void OneLine_ReplacesBreaksAndControls(string s)
    {
        var r = Log.OneLine(s);
        Assert.Equal(s.Length == 4 ? "a  b" : "a b", r); // CRLF — два знака, два пробела
    }

    [Fact] public void OneLine_KeepsOrdinaryText() => Assert.Equal("open 'Яндекс Музыка': окно #1", Log.OneLine("open 'Яндекс Музыка': окно #1"));
    [Fact] public void OneLine_Null_IsEmpty() => Assert.Equal("", Log.OneLine(null));

    [Fact]
    public void Write_ForgedLine_StaysOnOneLine()
    {
        var marker = "tv112-" + Guid.NewGuid().ToString("N");
        Log.Write($"open '{marker}\n12:00:00.000 FORGED claude: -> Done\u2028x'");
        var lines = TestLog.ReadAll().Split('\n').Where(l => l.Contains(marker)).ToArray();
        Assert.Single(lines);
        Assert.Contains("FORGED", lines[0]);
        Assert.DoesNotContain(TestLog.ReadAll().Split('\n'), l => l.TrimStart().StartsWith("12:00:00.000 FORGED"));
    }
}
