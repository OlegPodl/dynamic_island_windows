using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using DynamicIsland.Core;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv58Tests
{
    private static IReadOnlyList<LaunchCommand> Parse(string json) =>
        CommandList.Parse(json, _ => null, _ => true);

    private const string Two = @"[{""id"":""g"",""title"":""G"",""steps"":[
        {""path"":""C:/G/game.exe""},
        {""path"":""C:/AHK/ahk.exe"",""args"":[""C:/s/a b.ahk""]}]}]";

    [Fact]
    public void Steps_ParsedInOrder()
    {
        var c = Assert.Single(Parse(Two));
        Assert.Equal(2, c.Steps.Count);
        Assert.Equal(@"C:\G\game.exe", c.Steps[0].ExePath);
        Assert.Equal(@"C:\AHK\ahk.exe", c.Steps[1].ExePath);
        Assert.Equal(new[] { "C:/s/a b.ahk" }, c.Steps[1].Args);
    }

    [Fact]
    public void OldFormat_StillOneStep()
    {
        var c = Assert.Single(Parse(@"[{""id"":""a"",""title"":""A"",""path"":""C:/T/a.exe"",""args"":[""-x""]}]"));
        Assert.Single(c.Steps);
        Assert.Equal(new[] { "-x" }, c.Args);
    }

    [Theory]
    [InlineData(@"""steps"":[]")]
    [InlineData(@"""steps"":""x""")]
    [InlineData(@"""steps"":[1]")]
    [InlineData(@"""steps"":[{""path"":""C:/T/a.exe""},{""path"":""cmd.exe""}]")]
    [InlineData(@"""steps"":[{""path"":""C:/T/a.exe""},{""path"":""C:/T/s.ahk""}]")]
    [InlineData(@"""path"":""C:/T/a.exe"",""steps"":[{""path"":""C:/T/a.exe""}]")]
    public void BadSteps_RejectWholeEntry(string frag) =>
        Assert.Empty(Parse(@"[{""id"":""a"",""title"":""A""," + frag + "}]"));

    [Fact]
    public void TooManySteps_Rejected()
    {
        var st = string.Join(",", Enumerable.Repeat(@"{""path"":""C:/T/a.exe""}", CommandList.MaxSteps + 1));
        Assert.Empty(Parse(@"[{""id"":""a"",""title"":""A"",""steps"":[" + st + "]}]"));
        st = string.Join(",", Enumerable.Repeat(@"{""path"":""C:/T/a.exe""}", CommandList.MaxSteps));
        Assert.Single(Parse(@"[{""id"":""a"",""title"":""A"",""steps"":[" + st + "]}]"));
    }

    [Fact]
    public void RunSteps_FailureOfOne_DoesNotStopOthers()
    {
        var cmd = Assert.Single(Parse(Two));
        var started = new List<string>();
        var log = new List<string>();
        int ok = CommandList.RunSteps(cmd, s => { started.Add(s.ExePath); if (started.Count == 1) throw new Win32Exception(5); return true; }, log.Add);
        Assert.Equal(1, ok);
        Assert.Equal(2, started.Count);
        Assert.Single(log);
        Assert.DoesNotContain("a b.ahk", log[0]);
    }

    [Fact]
    public void RunSteps_FalseResult_Logged()
    {
        var cmd = Assert.Single(Parse(Two));
        var log = new List<string>();
        Assert.Equal(1, CommandList.RunSteps(cmd, s => s.ExePath.EndsWith("ahk.exe"), log.Add));
        Assert.Single(log);
    }

    [Fact]
    public void Elevation_OnlyOn740()
    {
        Assert.True(CommandLauncher.NeedsElevation(new Win32Exception(740)));
        Assert.False(CommandLauncher.NeedsElevation(new Win32Exception(2)));
        Assert.False(CommandLauncher.NeedsElevation(new Win32Exception(5)));
    }

    [Fact]
    public void ElevatedStartInfo_SameExe_RunAs_QuotedArgs()
    {
        var psi = CommandLauncher.ElevatedStartInfo(new LaunchStep(@"C:\G\game.exe", new[] { "a b", "&calc", "q\"x", @"d\" }));
        Assert.Equal(@"C:\G\game.exe", psi.FileName);
        Assert.Equal("runas", psi.Verb);
        Assert.True(psi.UseShellExecute);
        Assert.Equal(@"""a b"" &calc ""q\""x"" d\", psi.Arguments);
    }

    [Fact]
    public void QuoteArgs_EmptyAndTrailingBackslash()
    {
        Assert.Equal(@"""""", CommandLauncher.QuoteArgs(new[] { "" }));
        Assert.Equal(@"""a b\\""", CommandLauncher.QuoteArgs(new[] { @"a b\" }));
    }
}
