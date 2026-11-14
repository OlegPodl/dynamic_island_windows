using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class ClaudeHooksInstallerTests : IDisposable
{
    private const string Command = "\"C:/Apps/DynamicIsland/DynamicIsland.Hook.exe\"";
    private static readonly string[] Events = { "UserPromptSubmit", "PostToolUse", "Notification", "Stop", "SessionEnd" };

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "di-tests-" + Guid.NewGuid().ToString("N"));
    private string SettingsPath => Path.Combine(_dir, ".claude", "settings.json");

    public ClaudeHooksInstallerTests() => Directory.CreateDirectory(Path.Combine(_dir, ".claude"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private const string Foreign = """
        {
          // комментарий допустим
          "model": "opus",
          "hooks": {
            "Stop": [ { "hooks": [ { "type": "command", "command": "notify-send done" } ] } ],
            "PreToolUse": [ { "matcher": "Bash", "hooks": [ { "type": "command", "command": "guard.sh" } ] } ]
          },
        }
        """;

    private JsonObject ReadSettings() => (JsonObject)JsonNode.Parse(File.ReadAllText(SettingsPath))!;

    private static int OurEntries(JsonArray list) =>
        list.Count(n => n!.ToJsonString().Contains("DynamicIsland.Hook", StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void Install_NoFile_CreatesAllHooks()
    {
        Assert.Equal(ClaudeHooksInstaller.Ok, ClaudeHooksInstaller.Install(SettingsPath, Command));
        var hooks = (JsonObject)ReadSettings()["hooks"]!;
        foreach (var ev in Events)
            Assert.Equal(1, OurEntries((JsonArray)hooks[ev]!));
        Assert.False(File.Exists(SettingsPath + ClaudeHooksInstaller.BackupSuffix));
    }

    [Fact]
    public void Install_KeepsForeignHooksAndSettings()
    {
        File.WriteAllText(SettingsPath, Foreign);
        Assert.Equal(ClaudeHooksInstaller.Ok, ClaudeHooksInstaller.Install(SettingsPath, Command));

        var root = ReadSettings();
        Assert.Equal("opus", (string?)root["model"]);
        var hooks = (JsonObject)root["hooks"]!;
        var stop = (JsonArray)hooks["Stop"]!;
        Assert.Equal(2, stop.Count);
        Assert.Contains("notify-send done", stop.ToJsonString());
        Assert.Contains("guard.sh", hooks["PreToolUse"]!.ToJsonString());
        Assert.Equal(1, OurEntries(stop));
    }

    [Fact]
    public void Reinstall_DoesNotDuplicate()
    {
        File.WriteAllText(SettingsPath, Foreign);
        ClaudeHooksInstaller.Install(SettingsPath, Command);
        ClaudeHooksInstaller.Install(SettingsPath, Command);
        Assert.Equal(ClaudeHooksInstaller.Ok, ClaudeHooksInstaller.Install(SettingsPath, Command));

        var hooks = (JsonObject)ReadSettings()["hooks"]!;
        foreach (var ev in Events)
            Assert.Equal(1, OurEntries((JsonArray)hooks[ev]!));
        Assert.Equal(2, ((JsonArray)hooks["Stop"]!).Count);
    }

    [Fact]
    public void BrokenJson_IsNotOverwritten()
    {
        const string broken = "{ \"model\": \"opus\", \"hooks\": { ";
        File.WriteAllText(SettingsPath, broken);

        Assert.Equal(ClaudeHooksInstaller.InvalidSettings, ClaudeHooksInstaller.Install(SettingsPath, Command));
        Assert.Equal(broken, File.ReadAllText(SettingsPath));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(SettingsPath)!));
    }

    [Theory]
    [InlineData("[1, 2, 3]")]
    [InlineData("{ \"hooks\": [] }")]
    [InlineData("{ \"hooks\": { \"Stop\": \"echo\" } }")]
    public void UnexpectedStructure_IsNotOverwritten(string content)
    {
        File.WriteAllText(SettingsPath, content);
        Assert.Equal(ClaudeHooksInstaller.InvalidSettings, ClaudeHooksInstaller.Install(SettingsPath, Command));
        Assert.Equal(content, File.ReadAllText(SettingsPath));
    }

    [Fact]
    public void Backup_KeepsOriginal_AndIsNotOverwritten()
    {
        File.WriteAllText(SettingsPath, Foreign);
        ClaudeHooksInstaller.Install(SettingsPath, Command);
        var backup = SettingsPath + ClaudeHooksInstaller.BackupSuffix;
        Assert.Equal(Foreign, File.ReadAllText(backup));

        ClaudeHooksInstaller.Install(SettingsPath, "\"D:/Other/DynamicIsland.Hook.exe\"");
        Assert.Equal(Foreign, File.ReadAllText(backup));
        Assert.Contains("D:/Other", File.ReadAllText(SettingsPath));
    }

    [Fact]
    public void Install_LeavesNoTempFiles()
    {
        File.WriteAllText(SettingsPath, Foreign);
        ClaudeHooksInstaller.Install(SettingsPath, Command);
        var files = Directory.GetFiles(Path.GetDirectoryName(SettingsPath)!).Select(Path.GetFileName).OrderBy(x => x).ToArray();
        Assert.Equal(new[] { "settings.json", "settings.json" + ClaudeHooksInstaller.BackupSuffix }, files);
    }
}
