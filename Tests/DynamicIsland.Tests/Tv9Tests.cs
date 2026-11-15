using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using DynamicIsland.Core;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class LogMutexTests
{
    [Fact]
    public void MutexName_IsStablePerPath_CaseInsensitive()
    {
        Assert.Equal(Log.MutexName(@"C:\Users\a\log.txt"), Log.MutexName(@"c:\users\A\LOG.TXT"));
        Assert.NotEqual(Log.MutexName(@"C:\Users\a\log.txt"), Log.MutexName(@"C:\Users\b\log.txt"));
        Assert.StartsWith(@"Local\DynamicIsland.Log.", Log.MutexName(@"C:\x\log.txt"));
    }

    [Fact]
    public async Task Write_WaitsForMutexHeldByAnotherWriter()
    {
        // Другой процесс (хук) держит мьютекс журнала — пилюля ждёт его, а не пишет поверх
        var marker = "mutex-test-" + Guid.NewGuid().ToString("N");
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var holder = new Thread(() =>
        {
            using var m = new Mutex(false, Log.MutexName(Log.FilePath));
            m.WaitOne();
            held.Set();
            release.Wait();
            m.ReleaseMutex();
        });
        holder.Start();
        held.Wait();

        var write = Task.Run(() => Log.Write(marker));
        await Task.Delay(400);
        Assert.False(write.IsCompleted, "Log.Write не ждал мьютекс");
        Assert.DoesNotContain(marker, TestLog.ReadAll());

        release.Set();
        await write.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Contains(marker, TestLog.ReadAll());
        holder.Join();
    }
}

public sealed class HookInstallerTv9Tests : IDisposable
{
    private const string Command = "\"C:/Apps/DynamicIsland/DynamicIsland.Hook.exe\"";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "di-tests-" + Guid.NewGuid().ToString("N"));
    private string SettingsPath => Path.Combine(_dir, "settings.json");

    public HookInstallerTv9Tests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        ClaudeHooksInstaller.BeforeReplaceForTests = null;
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private JsonObject Read() => (JsonObject)JsonNode.Parse(File.ReadAllText(SettingsPath))!;

    private static string[] Commands(JsonObject root, string ev) =>
        ((JsonArray)root["hooks"]![ev]!).SelectMany(g => (JsonArray)g!["hooks"]!)
            .Select(h => (string)h!["command"]!).ToArray();

    [Theory]
    [InlineData("\"C:/Apps/DynamicIsland/DynamicIsland.Hook.exe\"", true)]
    [InlineData("\"C:/Users/x/dynamic island/bin/Debug/DynamicIsland.Hook.exe\"", true)]
    [InlineData("\"C:/Apps/DynamicIsland/DynamicIsland.exe\" claude-hook", true)]
    [InlineData("\"C:\\Apps\\DynamicIsland\\DYNAMICISLAND.HOOK.EXE\"", true)]
    [InlineData("\"C:/Apps/DynamicIsland/DynamicIsland.Hook.exe\" --verbose", false)]
    [InlineData("bash -c '\"C:/Apps/DynamicIsland/DynamicIsland.Hook.exe\"' | tee hook.log", false)]
    [InlineData("\"C:/Apps/MyDynamicIsland.Hook.exe\"", false)]
    [InlineData("echo DynamicIsland claude-hook", false)]
    [InlineData("\"C:/Apps/DynamicIsland/DynamicIsland.exe\" claude-hook && notify-send x", false)]
    public void IsOurCommand_ExactShapeOnly(string command, bool ours)
    {
        Assert.Equal(ours, ClaudeHooksInstaller.IsOurCommand(new JsonObject { ["type"] = "command", ["command"] = command }));
    }

    [Fact]
    public void UserHookMentioningPill_IsKept_OurOldCommandReplaced()
    {
        File.WriteAllText(SettingsPath, """
            { "hooks": { "Stop": [
              { "hooks": [
                { "type": "command", "command": "bash -c '\"C:/Apps/DynamicIsland/DynamicIsland.exe\" claude-hook' >> my.log" },
                { "type": "command", "command": "\"C:/Old/DynamicIsland.Hook.exe\"" } ] },
              { "hooks": [ { "type": "command", "command": "\"D:/Older/DynamicIsland.exe\" claude-hook" } ] }
            ] } }
            """);

        Assert.Equal(ClaudeHooksInstaller.Ok, ClaudeHooksInstaller.Install(SettingsPath, Command));

        var stop = Commands(Read(), "Stop");
        Assert.Contains("bash -c '\"C:/Apps/DynamicIsland/DynamicIsland.exe\" claude-hook' >> my.log", stop);
        Assert.DoesNotContain("\"C:/Old/DynamicIsland.Hook.exe\"", stop);
        Assert.DoesNotContain("\"D:/Older/DynamicIsland.exe\" claude-hook", stop);
        Assert.Equal(1, stop.Count(c => c == Command));
        Assert.Equal(2, ((JsonArray)Read()["hooks"]!["Stop"]!).Count); // группа пользователя + наша, пустых нет
    }

    [Fact]
    public void ConcurrentWrite_IsMergedNotLost()
    {
        File.WriteAllText(SettingsPath, """{ "model": "opus" }""");
        int calls = 0;
        ClaudeHooksInstaller.BeforeReplaceForTests = p =>
        {
            // Claude Code дописал настройку, пока мы сливали (только в первый раз)
            if (p == SettingsPath && Interlocked.Increment(ref calls) == 1)
                File.WriteAllText(p, """{ "model": "opus", "theme": "dark" }""");
        };

        Assert.Equal(ClaudeHooksInstaller.Ok, ClaudeHooksInstaller.Install(SettingsPath, Command));

        var root = Read();
        Assert.Equal("dark", (string?)root["theme"]);
        Assert.Equal("opus", (string?)root["model"]);
        Assert.Contains(Command, Commands(root, "Stop"));
        Assert.Equal(2, calls);
    }

    [Fact]
    public void FileThatKeepsChanging_IsLeftToTheOtherWriter()
    {
        File.WriteAllText(SettingsPath, """{ "n": 0 }""");
        int n = 0;
        ClaudeHooksInstaller.BeforeReplaceForTests = p => { if (p == SettingsPath) File.WriteAllText(p, $$"""{ "n": {{++n}} }"""); };

        Assert.Equal(ClaudeHooksInstaller.Failed, ClaudeHooksInstaller.Install(SettingsPath, Command));
        Assert.Equal(3, n);
        Assert.Equal("""{ "n": 3 }""", File.ReadAllText(SettingsPath)); // последнюю чужую запись не перетёрли
        Assert.False(File.Exists(SettingsPath + ".tmp-dynamic-island"));
    }
}

public class NotificationPollingTests
{
    [Fact]
    public void TimerStops_OnceEventIsConfirmed()
    {
        Assert.True(NotificationPolling.KeepTimer(eventWorks: false));
        Assert.False(NotificationPolling.KeepTimer(eventWorks: true));
        Assert.Equal(TimeSpan.FromSeconds(2), NotificationPolling.Interval);
    }
}
