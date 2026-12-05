using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using DynamicIsland.Core;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>Тесты не пишут в журнал владельца: до первого обращения к Log его папка уводится во временную.</summary>
internal static class TestLog
{
    public static readonly string Dir = Path.Combine(Path.GetTempPath(), "di-tests-log-" + Guid.NewGuid().ToString("N")); // не PID: он переиспользуется, и прогон читал бы чужой журнал

    public static string FilePath => Path.Combine(Dir, "log.txt");

    [ModuleInitializer]
    internal static void Init() => Log.RedirectForTests(Dir);

    public static string ReadAll()
    {
        try
        {
            // Читаем, не мешая пишущим: File.ReadAllText не делит доступ на запись — параллельный тест терял строку,
            // а читатель получал "" (редкое падение Tv82 на полном прогоне)
            using var f = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var r = new StreamReader(f);
            return r.ReadToEnd();
        }
        catch (IOException) { return ""; }
    }
}

public class LogPathTests
{
    [Fact]
    public void ReadAll_WhileSomeoneWrites_StillReads()
    {
        Log.Write("tests: shared read");
        using var writer = new FileStream(TestLog.FilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        Assert.Contains("tests: shared read", TestLog.ReadAll());
    }

    [Fact]
    public void TestsWriteToTheirOwnLog()
    {
        Assert.Equal(TestLog.FilePath, Log.FilePath);
        Log.Write("tests: log redirected");
        Assert.True(File.Exists(TestLog.FilePath));
    }

    [Fact]
    public void DefaultPath_IsLocalAppData_AndIgnoresEnvironment()
    {
        // pentester TV-5 L2: переменная окружения из проектного settings.json не должна уводить журнал
        Environment.SetEnvironmentVariable("DYNAMICISLAND_LOG_DIR", Path.GetTempPath());
        try
        {
            var expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DynamicIsland", "log.txt");
            Assert.Equal(expected, Log.ComputeDefaultPath());
            Assert.Equal(expected, Log.DefaultPath);
        }
        finally
        {
            Environment.SetEnvironmentVariable("DYNAMICISLAND_LOG_DIR", null);
        }
    }
}

public class Tv6Tests
{
    [Fact]
    public void Notify_NoServer_IsLogged()
    {
        var pipe = "DynamicIsland.Tests.NoServer." + Guid.NewGuid().ToString("N");
        Assert.Equal(ApiClient.ExitNotDelivered, ApiClient.Notify(new[] { "notify", "t" }, pipe));
        Assert.Contains(pipe, TestLog.ReadAll());
    }

    [Fact]
    public void HookSend_NoServer_IsNotLogged()
    {
        // Хук без пилюли срабатывает на каждое событие Claude — строка в журнал на каждое было бы мусором
        var pipe = "DynamicIsland.Tests.NoServer." + Guid.NewGuid().ToString("N");
        Assert.Equal(ApiClient.Result.NotRunning, ApiClient.Send("{}", pipe));
        Assert.DoesNotContain(pipe, TestLog.ReadAll());
    }

    [Theory]
    [InlineData(@"C:\x%PATH%y\DynamicIsland.Hook.exe")]
    [InlineData(@"C:\100%\DynamicIsland.Hook.exe")]
    public void PercentInPath_IsRefused(string path)
    {
        Assert.Throws<ArgumentException>(() => ClaudeHooksInstaller.QuotePath(path));
    }

    [Fact]
    public void TagCharsOutsideBmp_AreReplaced()
    {
        // U+E0041 U+E0042 — невидимые «теги» (категория Cf вне BMP, суррогатные пары)
        var title = "a" + char.ConvertFromUtf32(0xE0041) + char.ConvertFromUtf32(0xE0042) + "b";
        Assert.Equal("a  b", LocalApiMessages.Clean(title, 100, false));
    }

    [Fact]
    public void OrdinaryEmojiOutsideBmp_IsKept()
    {
        Assert.Equal("ok \U0001F600", LocalApiMessages.Clean("ok \U0001F600", 100, false));
    }
}

public class ApiClientTests
{
    private static string NewPipe() => "DynamicIsland.Tests." + Guid.NewGuid().ToString("N");

    [Fact]
    public void BuildNotify_MapsArguments()
    {
        var full = JsonNode.Parse(ApiClient.BuildNotify(new[] { "notify", "T", "B", "A" })!)!;
        Assert.Equal("notify", (string?)full["type"]);
        Assert.Equal("T", (string?)full["title"]);
        Assert.Equal("B", (string?)full["body"]);
        Assert.Equal("A", (string?)full["app"]);

        var shortArgs = JsonNode.Parse(ApiClient.BuildNotify(new[] { "notify", "T" })!)!;
        Assert.Null(shortArgs["body"]);
        Assert.Null(shortArgs["app"]);
    }

    [Fact]
    public void Notify_WithoutTitle_IsUsageError()
    {
        Assert.Null(ApiClient.BuildNotify(new[] { "notify" }));
        Assert.Equal(ApiClient.ExitUsage, ApiClient.Notify(new[] { "notify" }, NewPipe()));
    }

    [Fact]
    public void Notify_NoServer_FailsFastWithCode2()
    {
        // Пилюля не запущена: ждать таймаут подключения незачем — хук не должен тормозить Claude
        var sw = Stopwatch.StartNew();
        int code = ApiClient.Notify(new[] { "notify", "t" }, NewPipe(), timeoutMs: 5000);
        sw.Stop();
        Assert.Equal(ApiClient.ExitNotDelivered, code);
        Assert.True(sw.ElapsedMilliseconds < 1000, $"ждали {sw.ElapsedMilliseconds} мс");
    }

    [Fact]
    public async Task Burst_OfTwentyClients_AllDelivered()
    {
        // 20 одновременных клиентов на 4 экземпляра канала, каждое сообщение держит экземпляр 150 мс:
        // последние ждут свободный экземпляр ~750 мс — дольше прежних 300 мс таймаута клиента
        var pipe = NewPipe();
        using var server = new LocalApiServer(pipe, TimeSpan.FromSeconds(2));
        int received = 0;
        server.MessageReceived += _ => { Thread.Sleep(150); Interlocked.Increment(ref received); };
        server.Start();
        await Task.Delay(100); // экземпляры канала созданы

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => Task.Factory.StartNew(
            () => ApiClient.Send($"{{\"type\":\"notify\",\"title\":\"n{i}\"}}", pipe),
            TaskCreationOptions.LongRunning)));

        Assert.All(results, r => Assert.Equal(ApiClient.Result.Sent, r));
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (Volatile.Read(ref received) < 20 && DateTime.UtcNow < deadline) await Task.Delay(20);
        Assert.Equal(20, Volatile.Read(ref received));
    }
}

public class ClaudeOriginTests
{
    private static JsonElement Json(string s)
    {
        using var doc = JsonDocument.Parse(s);
        return doc.RootElement.Clone();
    }

    [Fact]
    public void Pids_AreCapped()
    {
        var many = string.Join(",", Enumerable.Range(1, 10_000));
        var (_, pids) = LocalApiMessages.ToClaudeOrigin(Json($"{{\"type\":\"claude\",\"pids\":[{many}]}}"));
        Assert.Equal(LocalApiMessages.MaxPids, pids!.Length);
        Assert.Equal(Enumerable.Range(1, LocalApiMessages.MaxPids), pids);
    }

    [Fact]
    public void Garbage_IsSkipped_NotFatal()
    {
        var (hwnd, pids) = LocalApiMessages.ToClaudeOrigin(Json(
            "{\"hwnd\":123,\"pids\":[5,\"x\",-1,0,1e20,3.5,7]}"));
        Assert.Equal(123, hwnd);
        Assert.Equal(new[] { 5, 7 }, pids);

        var (h2, p2) = LocalApiMessages.ToClaudeOrigin(Json("{\"hwnd\":\"oops\",\"pids\":{}}"));
        Assert.Equal(0, h2);
        Assert.Null(p2);
    }
}

public class CleanInvisibleTests
{
    [Theory]
    [InlineData("a\u200Bb")] // zero-width space
    [InlineData("a\u200Cb")] // ZWNJ
    [InlineData("a\u2060b")] // word joiner
    [InlineData("a\uFEFFb")] // BOM / ZWNBSP
    [InlineData("a\u2028b")] // line separator: в WPF дал бы перенос строки в заголовке
    [InlineData("a\u2029b")] // paragraph separator
    [InlineData("a\u200Db")] // ZWJ не между эмодзи
    public void InvisibleChars_AreReplaced(string title)
    {
        Assert.Equal("a b", LocalApiMessages.Clean(title, 100, keepNewLines: false));
        Assert.Equal("a b", LocalApiMessages.Clean(title, 100, keepNewLines: true));
    }

    [Fact]
    public void EmojiZwjSequence_IsKept()
    {
        const string family = "\U0001F468\u200D\U0001F469\u200D\U0001F467"; // семья
        const string heartOnFire = "\u2764\uFE0F\u200D\U0001F525";
        Assert.Equal(family, LocalApiMessages.Clean(family, 100, false));
        Assert.Equal(heartOnFire, LocalApiMessages.Clean(heartOnFire, 100, false));
    }
}

public class HookEventBudgetTests
{
    private static int EnvelopeBytes(JsonNode? slim)
    {
        var msg = new JsonObject
        {
            ["type"] = "claude", ["event"] = slim?.DeepClone(), ["hwnd"] = long.MaxValue,
            ["pids"] = new JsonArray(Enumerable.Range(0, 12).Select(_ => (JsonNode?)int.MaxValue).ToArray()),
        };
        return Encoding.UTF8.GetByteCount(msg.ToJsonString());
    }

    [Fact]
    public void CyrillicFields_FitPipeLimit_EventNotLost()
    {
        // qa Д2: 6 полей по 3000 «я» — после escape-последовательностей ~72 КБ, событие выбрасывалось целиком
        var ev = new JsonObject { ["hook_event_name"] = "Notification", ["session_id"] = "s1" };
        for (int i = 0; i < 6; i++) ev["f" + i] = new string('я', 3000);

        var slim = (JsonObject)HookEvent.Slim(ev)!;
        Assert.True(EnvelopeBytes(slim) < LocalApiServer.MaxMessageBytes, $"{EnvelopeBytes(slim)} байт");
        Assert.Equal("Notification", (string?)slim["hook_event_name"]);
        Assert.Equal("s1", (string?)slim["session_id"]);
        Assert.Equal(HookEvent.MaxStringLength, ((string)slim["f0"]!).Length); // первые длинные поля целиком
    }

    [Fact]
    public void ShortFields_AreNotCrowdedOutByLongOnes()
    {
        var ev = new JsonObject();
        for (int i = 0; i < 100; i++) ev["long" + i] = new string('я', 3000);
        ev["hook_event_name"] = "Stop"; // в конце объекта
        ev["n"] = 5;

        var slim = (JsonObject)HookEvent.Slim(ev)!;
        Assert.True(EnvelopeBytes(slim) < LocalApiServer.MaxMessageBytes);
        Assert.Equal("Stop", (string?)slim["hook_event_name"]);
        Assert.Equal(5, (int)slim["n"]!);
    }

    [Fact]
    public void BareStringEvent_FitsToo()
    {
        var slim = HookEvent.Slim(JsonValue.Create(new string('я', 100_000)));
        Assert.True(EnvelopeBytes(slim) < LocalApiServer.MaxMessageBytes);
    }
}

public class HookCommandQuotingTests
{
    [Fact]
    public void PlainPath_IsDoubleQuotedWithForwardSlashes()
    {
        Assert.Equal("\"C:/Program Files/Dynamic Island & Co/DynamicIsland.Hook.exe\"",
            ClaudeHooksInstaller.QuotePath(@"C:\Program Files\Dynamic Island & Co\DynamicIsland.Hook.exe"));
    }

    [Theory]
    [InlineData(@"C:\Users\x\$(calc)\DynamicIsland.Hook.exe")]
    [InlineData(@"C:\Users\x\$HOME\DynamicIsland.Hook.exe")]
    [InlineData(@"C:\Users\x\`calc`\DynamicIsland.Hook.exe")]
    public void ShellExpandingPath_IsRefused(string path)
    {
        Assert.Throws<ArgumentException>(() => ClaudeHooksInstaller.QuotePath(path));
    }
}
