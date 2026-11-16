using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using DynamicIsland.Core;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv29Tests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 17, 12, 0, 0, TimeSpan.Zero);
    private static long R(TimeSpan d) => (Now + d).ToUnixTimeSeconds();

    private static string Json(string p5 = "42.4", long? r5 = null, string p7 = "18", long? r7 = null) =>
        "{\"rate_limits\":{\"five_hour\":{\"used_percentage\":" + p5 + ",\"resets_at\":" + (r5 ?? R(TimeSpan.FromHours(3))) +
        "},\"seven_day\":{\"used_percentage\":" + p7 + ",\"resets_at\":" + (r7 ?? R(TimeSpan.FromDays(3))) + "}}}";

    [Fact]
    public void Parse_Normal_BothWindows()
    {
        var s = UsageLimits.ParseStatusJson(Json(), Now)!;
        Assert.Equal(42, s.Hour!.Percent);
        Assert.Equal(18, s.Week!.Percent);
        Assert.Equal(Now + TimeSpan.FromHours(3), s.Hour.ResetsAt);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("100.5")]
    [InlineData("1e308")]
    [InlineData("\"42\"")]
    [InlineData("null")]
    public void Parse_BadPercent_DropsThatWindowOnly(string p)
    {
        var s = UsageLimits.ParseStatusJson(Json(p5: p), Now)!;
        Assert.Null(s.Hour);
        Assert.Equal(18, s.Week!.Percent);
    }

    [Fact]
    public void Parse_Percent_BoundariesAccepted()
    {
        Assert.Equal(0, UsageLimits.ParseStatusJson(Json(p5: "0"), Now)!.Hour!.Percent);
        Assert.Equal(100, UsageLimits.ParseStatusJson(Json(p5: "100"), Now)!.Hour!.Percent);
    }

    [Fact]
    public void Parse_ResetsOutsideRange_DropsWindow()
    {
        Assert.Null(UsageLimits.ParseStatusJson(Json(r5: R(TimeSpan.FromDays(-2))), Now)!.Hour);
        Assert.Null(UsageLimits.ParseStatusJson(Json(r5: R(TimeSpan.FromDays(9))), Now)!.Hour);
        Assert.Null(UsageLimits.ParseStatusJson(Json(r5: long.MaxValue), Now)!.Hour);
        Assert.Null(UsageLimits.ParseStatusJson(Json(r5: long.MinValue), Now)!.Hour);
        Assert.NotNull(UsageLimits.ParseStatusJson(Json(r5: R(TimeSpan.FromHours(-20))), Now)!.Hour);
        Assert.NotNull(UsageLimits.ParseStatusJson(Json(r5: R(TimeSpan.FromDays(7))), Now)!.Hour);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"rate_limits\":5}")]
    [InlineData("{\"rate_limits\":{}}")]
    public void Parse_GarbageOrNoLimits_IsNull(string json) => Assert.Null(UsageLimits.ParseStatusJson(json, Now));

    [Fact]
    public void Parse_TooBig_IsNull() =>
        Assert.Null(UsageLimits.ParseStatusJson(Json() + new string(' ', UsageLimits.MaxInputBytes), Now));

    [Fact]
    public void Message_RoundTrips_AndPillRechecksBounds()
    {
        var snap = UsageLimits.ParseStatusJson(Json(), Now)!;
        using var ok = JsonDocument.Parse(UsageLimits.BuildMessage(snap));
        var back = UsageLimits.FromMessage(ok.RootElement, Now)!;
        Assert.Equal(snap, back);

        // сообщение в канал мог прислать кто угодно: рамки применяются заново
        using var bad = JsonDocument.Parse("{\"type\":\"usage\",\"h\":{\"p\":999,\"r\":" + R(TimeSpan.FromHours(1)) + "},\"d\":{\"p\":5,\"r\":" + long.MaxValue + "}}");
        Assert.Null(UsageLimits.FromMessage(bad.RootElement, Now));
        using var half = JsonDocument.Parse("{\"type\":\"usage\",\"h\":{\"p\":7,\"r\":" + R(TimeSpan.FromHours(1)) + "}}");
        var h = UsageLimits.FromMessage(half.RootElement, Now)!;
        Assert.Equal(7, h.Hour!.Percent);
        Assert.Null(h.Week);
    }

    [Fact]
    public void Fresh_DropsAlreadyResetWindows()
    {
        var s = new UsageSnapshot(new UsageWindow(50, Now - TimeSpan.FromMinutes(1)), new UsageWindow(10, Now + TimeSpan.FromHours(1)));
        var f = s.Fresh(Now)!;
        Assert.Null(f.Hour);
        Assert.Equal(10, f.Week!.Percent);
        Assert.Null(new UsageSnapshot(s.Hour, null).Fresh(Now));
    }

    [Fact]
    public void FormatLine_ShowsWhatExists()
    {
        Assert.Equal("5ч 42% · 7д 18%", UsageLimits.FormatLine(UsageLimits.ParseStatusJson(Json(), Now)));
        Assert.Equal("7д 18%", UsageLimits.FormatLine(new UsageSnapshot(null, new UsageWindow(18, Now))));
        Assert.Equal("лимит: нет данных", UsageLimits.FormatLine(null));
        Assert.Equal("лимит: нет данных", UsageLimits.FormatLine(new UsageSnapshot(null, null)));
    }

    [Fact]
    public void StatusLineProcess_ReturnsLine_AndMessageOnlyWithData()
    {
        var line = StatusLineCommand.Process(Json(), Now, out var msg);
        Assert.Equal("5ч 42% · 7д 18%", line);
        Assert.Contains("\"type\":\"usage\"", msg);

        line = StatusLineCommand.Process("{}", Now, out msg);
        Assert.Equal("лимит: нет данных", line);
        Assert.Null(msg);
    }

    // ---------- установщик statusLine ----------

    private static string TempSettings(string? content)
    {
        var dir = Path.Combine(Path.GetTempPath(), "di-tv29-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var p = Path.Combine(dir, "settings.json");
        if (content != null) File.WriteAllText(p, content);
        return p;
    }

    private const string Cmd = "\"C:/Apps/DynamicIsland.Hook.exe\" statusline";

    [Fact]
    public void InstallStatusLine_NoFile_Writes()
    {
        var p = TempSettings(null);
        Assert.Equal(ClaudeHooksInstaller.Ok, ClaudeHooksInstaller.InstallStatusLine(p, Cmd));
        var root = JsonNode.Parse(File.ReadAllText(p))!;
        Assert.Equal("command", (string?)root["statusLine"]!["type"]);
        Assert.Equal(Cmd, (string?)root["statusLine"]!["command"]);
    }

    [Fact]
    public void InstallStatusLine_ForeignStatusLine_IsKeptAndRefused()
    {
        var original = "{\"statusLine\":{\"type\":\"command\",\"command\":\"bash ~/my.sh\"},\"model\":\"x\"}";
        var p = TempSettings(original);
        Assert.Equal(ClaudeHooksInstaller.HasOtherStatusLine, ClaudeHooksInstaller.InstallStatusLine(p, Cmd));
        Assert.Equal(original, File.ReadAllText(p));
    }

    [Fact]
    public void InstallStatusLine_WeirdStatusLineShape_IsNotOverwritten()
    {
        var original = "{\"statusLine\":\"just a string\"}";
        var p = TempSettings(original);
        Assert.Equal(ClaudeHooksInstaller.HasOtherStatusLine, ClaudeHooksInstaller.InstallStatusLine(p, Cmd));
        Assert.Equal(original, File.ReadAllText(p));
    }

    [Fact]
    public void InstallStatusLine_OurOwnOld_IsReplaced_AndOtherKeysKept()
    {
        var p = TempSettings("{\"model\":\"x\",\"statusLine\":{\"type\":\"command\",\"command\":\"\\\"D:/Old/DynamicIsland.Hook.exe\\\" statusline\"}}");
        Assert.Equal(ClaudeHooksInstaller.Ok, ClaudeHooksInstaller.InstallStatusLine(p, Cmd));
        var root = JsonNode.Parse(File.ReadAllText(p))!;
        Assert.Equal(Cmd, (string?)root["statusLine"]!["command"]);
        Assert.Equal("x", (string?)root["model"]);
    }

    [Fact]
    public void InstallStatusLine_BrokenJson_IsNotTouched()
    {
        var p = TempSettings("{ not json");
        Assert.Equal(ClaudeHooksInstaller.InvalidSettings, ClaudeHooksInstaller.InstallStatusLine(p, Cmd));
        Assert.Equal("{ not json", File.ReadAllText(p));
    }

    [Fact]
    public void InstallStatusLine_MakesOneTimeBackup()
    {
        var p = TempSettings("{\"model\":\"x\"}");
        ClaudeHooksInstaller.InstallStatusLine(p, Cmd);
        Assert.Equal("{\"model\":\"x\"}", File.ReadAllText(p + ClaudeHooksInstaller.BackupSuffix));
    }

    [Fact]
    public void IsOurStatusLine_ExactMatchOnly()
    {
        JsonNode N(string c) => new JsonObject { ["type"] = "command", ["command"] = c };
        Assert.True(ClaudeHooksInstaller.IsOurStatusLine(N(Cmd)));
        Assert.False(ClaudeHooksInstaller.IsOurStatusLine(N(Cmd + " | tee x")));
        Assert.False(ClaudeHooksInstaller.IsOurStatusLine(N("bash -c \"C:/Apps/DynamicIsland.Hook.exe\" statusline")));
        Assert.False(ClaudeHooksInstaller.IsOurStatusLine(JsonValue.Create("x")));
    }

    [Fact]
    public void Install_Hooks_StillWorks_AndLeavesStatusLineAlone()
    {
        var p = TempSettings("{\"statusLine\":{\"type\":\"command\",\"command\":\"mine\"}}");
        Assert.Equal(ClaudeHooksInstaller.Ok, ClaudeHooksInstaller.Install(p, "\"C:/Apps/DynamicIsland.Hook.exe\""));
        var root = JsonNode.Parse(File.ReadAllText(p))!;
        Assert.Equal("mine", (string?)root["statusLine"]!["command"]);
        Assert.NotNull(root["hooks"]!["Stop"]);
    }
}
