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

/// <summary>Тесты на время: не параллельно с остальными (pentester T1 — флаки под нагрузкой xUnit).</summary>
[CollectionDefinition(nameof(TimingSensitive), DisableParallelization = true)]
public sealed class TimingSensitive { }

[Collection(nameof(TimingSensitive))]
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
    public async Task Write_WaitsBriefly_ForForeignHolder_ThenWritesAnyway()
    {
        // Другой процесс держит мьютекс журнала: ждём недолго (UI-поток не подвисает) и строку не теряем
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
        try
        {
            // Меряем только сам Log.Write (не запуск Task.Run в пуле); верхняя граница с запасом под нагрузкой,
            // но заметно ниже прежних 2 с ожидания — мутант «ждать 2 с» её не проходит
            long elapsed = await Task.Run(() =>
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                Log.Write(marker);
                return sw.ElapsedMilliseconds;
            }).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(elapsed >= 150, $"не ждал мьютекс: {elapsed} мс");
            Assert.True(elapsed < 1500, $"ждал слишком долго: {elapsed} мс");
            Assert.Contains(marker, TestLog.ReadAll());
        }
        finally
        {
            release.Set();
            holder.Join();
        }
    }

    [Fact]
    public void Mutex_IsOpenedOncePerPath()
    {
        Log.Write("warm-up");
        int before = Log.MutexOpenCount;
        for (int i = 0; i < 20; i++) Log.Write("cached " + i);
        Assert.Equal(before, Log.MutexOpenCount);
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
    [InlineData("mywrap.sh \"C:/Apps/DynamicIsland/DynamicIsland.Hook.exe\"", false)]
    [InlineData("echo hi && \"C:/Apps/DynamicIsland/DynamicIsland.Hook.exe\"", false)]
    [InlineData("\"C:/Apps/DynamicIsland/DynamicIsland.Hook.exe\"\n", false)]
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
    private static readonly TimeSpan Min = TimeSpan.FromMinutes(1);

    [Fact]
    public void Interval_FastUntilEventConfirmed_ThenSafety()
    {
        Assert.Equal(TimeSpan.FromSeconds(2), NotificationPolling.TimerInterval(eventWorks: false));
        Assert.Equal(TimeSpan.FromMinutes(5), NotificationPolling.TimerInterval(eventWorks: true));
    }

    [Fact]
    public void SafetyTimer_SkipsWhenEventWasRecent()
    {
        Assert.False(NotificationPolling.ShouldReconcile(fromTimer: true, eventWorks: true, 4 * Min));
        Assert.True(NotificationPolling.ShouldReconcile(fromTimer: true, eventWorks: true, 5 * Min));
        Assert.True(NotificationPolling.ShouldReconcile(fromTimer: true, eventWorks: false, TimeSpan.Zero));
        Assert.True(NotificationPolling.ShouldReconcile(fromTimer: false, eventWorks: true, TimeSpan.Zero));
    }

    [Fact]
    public void MissedEvent_OnlyForSafetyCheckWithDifference()
    {
        Assert.True(NotificationPolling.IsMissedEvent(true, true, freshCount: 1, oldCount: 3, newCount: 3));
        Assert.True(NotificationPolling.IsMissedEvent(true, true, freshCount: 0, oldCount: 3, newCount: 2));
        Assert.False(NotificationPolling.IsMissedEvent(true, true, freshCount: 0, oldCount: 3, newCount: 3));
        Assert.False(NotificationPolling.IsMissedEvent(false, true, freshCount: 1, oldCount: 3, newCount: 4)); // по событию
        Assert.False(NotificationPolling.IsMissedEvent(true, false, freshCount: 1, oldCount: 3, newCount: 4)); // ранний опрос
    }
}
