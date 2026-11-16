using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using DynamicIsland.Core;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv28Tests
{
    private static IReadOnlyList<LaunchCommand> Parse(string json, Func<string, string?>? link = null,
        Func<string, bool>? exists = null) =>
        CommandList.Parse(json, link ?? (_ => null), exists ?? (_ => true));

    private static string Entry(string id, string title, string path, object[]? args = null)
    {
        var d = new Dictionary<string, object> { ["id"] = id, ["title"] = title, ["path"] = path };
        if (args != null) d["args"] = args;
        return JsonSerializer.Serialize(d);
    }

    private static string One(string path, object[]? args = null) => "[" + Entry("a", "A", path, args) + "]";

    [Fact]
    public void GoodEntry_IsAccepted()
    {
        var r = Parse(One(@"C:\Tools\app.exe", new object[] { "-x", "a b" }));
        var c = Assert.Single(r);
        Assert.Equal("a", c.Id);
        Assert.Equal(@"C:\Tools\app.exe", c.ExePath);
        Assert.Equal(new[] { "-x", "a b" }, c.Args);
    }

    [Theory]
    [InlineData(@"\\server\share\app.exe")]
    [InlineData(@"\\?\C:\Tools\app.exe")]
    [InlineData(@"\\.\C:\Tools\app.exe")]
    [InlineData(@"app.exe")]
    [InlineData(@"tools\app.exe")]
    [InlineData(@"C:app.exe")]
    [InlineData(@"C:\Tools\..\Windows\app.exe")]
    [InlineData(@"C:\Tools\app.exe:stream")]
    [InlineData(@"C:\Tools\a:b.exe")]
    [InlineData(@"C:\Tools\app.bat")]
    [InlineData(@"C:\Tools\app.cmd")]
    [InlineData(@"C:\Tools\script.ps1")]
    [InlineData(@"C:\Tools\readme.txt")]
    [InlineData(@"cmd.exe")]
    public void BadPaths_AreRejected(string path) => Assert.Empty(Parse(One(path)));

    [Fact]
    public void MissingFile_IsRejected() =>
        Assert.Empty(Parse(One(@"C:\Tools\app.exe"), exists: _ => false));

    [Fact]
    public void Lnk_IsResolvedToExe_AndTargetIsChecked()
    {
        var ok = Parse(One(@"C:\Links\x.lnk"), link: l => @"C:\Tools\real.exe");
        Assert.Equal(@"C:\Tools\real.exe", Assert.Single(ok).ExePath);

        Assert.Empty(Parse(One(@"C:\Links\x.lnk"), link: _ => @"C:\Tools\evil.bat"));
        Assert.Empty(Parse(One(@"C:\Links\x.lnk"), link: _ => @"\\srv\s\a.exe"));
        Assert.Empty(Parse(One(@"C:\Links\x.lnk"), link: _ => null));
    }

    [Theory]
    [InlineData("A")]
    [InlineData("")]
    [InlineData("a b")]
    [InlineData("a;b")]
    [InlineData("this-id-is-way-too-long-for-the-limit-of-32")]
    public void BadIds_AreRejected(string id) =>
        Assert.Empty(Parse("[" + Entry(id, "T", @"C:\T\a.exe") + "]"));

    [Fact]
    public void BadTitleOrArgs_AreRejected()
    {
        Assert.Empty(Parse(One(@"C:\T\a.exe", new object[] { 1 })));
        Assert.Empty(Parse(One(@"C:\T\a.exe", new object[] { new string('x', CommandList.MaxArgLength + 1) })));
        Assert.Empty(Parse(One(@"C:\T\a.exe", new object[] { "a\nb" })));
        Assert.Empty(Parse(One(@"C:\T\a.exe", Enumerable.Repeat((object)"x", CommandList.MaxArgs + 1).ToArray())));
        Assert.Empty(Parse("[" + Entry("a", new string('t', CommandList.MaxTitleLength + 1), @"C:\T\a.exe") + "]"));
        Assert.Empty(Parse("[{\"id\":\"a\",\"title\":\"T\",\"path\":\"C:\\\\T\\\\a.exe\",\"args\":\"-x\"}]"));
    }

    [Fact]
    public void Limits_FileSizeCountAndDuplicates()
    {
        var items = Enumerable.Range(0, 80).Select(i => Entry("c" + i, "T", @"C:\T\a.exe"));
        Assert.Equal(CommandList.MaxCommands, Parse("[" + string.Join(",", items) + "]").Count);

        var dup = Entry("a", "T", @"C:\T\a.exe");
        Assert.Single(Parse("[" + dup + "," + dup + "]"));

        Assert.Empty(Parse("[" + new string(' ', CommandList.MaxFileBytes + 1) + "]"));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("[1,\"x\",null]")]
    public void Garbage_GivesEmpty(string json) => Assert.Empty(Parse(json));

    [Fact]
    public void BadEntry_DoesNotKillGoodOnes()
    {
        var json = "[" + Entry("bad id", "T", @"C:\T\a.exe") + "," + Entry("ok", "T", @"C:\T\a.exe") + "]";
        Assert.Equal("ok", Assert.Single(Parse(json)).Id);
    }

    [Fact]
    public void StartInfo_NoShell_ArgsOneByOne()
    {
        var cmd = new LaunchCommand("a", "A", @"C:\Tools\app.exe", new[] { "x y", "&calc" });
        var psi = CommandLauncher.StartInfo(cmd);
        Assert.False(psi.UseShellExecute);
        Assert.Equal(@"C:\Tools\app.exe", psi.FileName);
        Assert.Equal(new[] { "x y", "&calc" }, psi.ArgumentList.ToArray());
        Assert.Equal("", psi.Arguments);
        Assert.Equal(@"C:\Tools", psi.WorkingDirectory);
    }

    [Fact]
    public void Run_UnknownOrEmptyId_DoesNothing()
    {
        Assert.False(CommandLauncher.Run(null));
        Assert.False(CommandLauncher.Run(""));
        Assert.False(CommandLauncher.Run("no-such-command-id"));
    }

    [Fact]
    public void FilePath_LivesNextToSettings_AndBenchIsSeparate()
    {
        Assert.EndsWith(@"DynamicIsland\commands.json", CommandLauncher.FilePath(false));
        Assert.EndsWith(@"DynamicIsland.Bench\commands.json", CommandLauncher.FilePath(true));
    }
}
