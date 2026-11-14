using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using DynamicIsland.Core;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class LocalApiMessagesTests
{
    private static JsonElement Json(object o)
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(o));
        return doc.RootElement.Clone();
    }

    [Fact]
    public void Notify_AppIsMarkedAsScript()
    {
        var item = LocalApiMessages.ToNotifyItem(Json(new { type = "notify", title = "Новое сообщение", app = "Telegram" }));
        Assert.NotNull(item);
        Assert.Equal("Скрипт · Telegram", item!.AppName);
        Assert.Equal("Новое сообщение", item.Title);
    }

    [Fact]
    public void Notify_WithoutApp_IsScript()
    {
        var item = LocalApiMessages.ToNotifyItem(Json(new { type = "notify", title = "t" }))!;
        Assert.Equal("Скрипт", item.AppName);
        Assert.Null(item.Body);
    }

    [Fact]
    public void Notify_LongFieldsAreTruncated()
    {
        var item = LocalApiMessages.ToNotifyItem(Json(new
        {
            type = "notify",
            title = new string('t', 10_000),
            body = new string('b', 10_000),
            app = new string('a', 10_000),
        }))!;
        Assert.Equal(LocalApiMessages.MaxTitleLength, item.Title.Length);
        Assert.EndsWith("…", item.Title);
        Assert.Equal(LocalApiMessages.MaxBodyLength, item.Body!.Length);
        Assert.Equal(LocalApiMessages.MaxAppLength, item.AppName!.Length - "Скрипт · ".Length);
    }

    [Fact]
    public void Notify_ControlAndBidiCharsAreReplaced()
    {
        var item = LocalApiMessages.ToNotifyItem(Json(new
        {
            type = "notify", title = "a\r\nb‮c", body = "line1\nline2\u0007", app = "Tele‮gram",
        }))!;
        Assert.Equal("a  b c", item.Title);
        Assert.Equal("line1\nline2", item.Body);
        Assert.Equal("Скрипт · Tele gram", item.AppName);
    }

    [Fact]
    public void Notify_Empty_IsIgnored()
    {
        Assert.Null(LocalApiMessages.ToNotifyItem(Json(new { type = "notify", title = "   " })));
        Assert.Null(LocalApiMessages.ToNotifyItem(Json(new { type = "notify", title = 5 })));
    }

    [Fact]
    public void Truncate_DoesNotSplitSurrogatePair()
    {
        var s = "ab" + "\U0001F600" + "cd"; // смайлик — два char
        var cut = HookEvent.Truncate(s, 3);
        Assert.Equal("ab", cut);
    }
}

public class ReadLimitedTests
{
    [Fact]
    public async Task UnderLimit_ReturnsText()
    {
        var bytes = Encoding.UTF8.GetBytes("{\"type\":\"notify\",\"title\":\"привет\"}");
        var text = await LocalApiServer.ReadLimitedAsync(new MemoryStream(bytes), 1024, CancellationToken.None);
        Assert.Equal("{\"type\":\"notify\",\"title\":\"привет\"}", text);
    }

    [Fact]
    public async Task ExactlyLimit_IsAccepted()
    {
        var text = await LocalApiServer.ReadLimitedAsync(new MemoryStream(new byte[100]), 100, CancellationToken.None);
        Assert.NotNull(text);
    }

    [Fact]
    public async Task OverLimit_ReturnsNull()
    {
        var big = new MemoryStream(new byte[LocalApiServer.MaxMessageBytes + 1]);
        Assert.Null(await LocalApiServer.ReadLimitedAsync(big, LocalApiServer.MaxMessageBytes, CancellationToken.None));
    }
}

public class HookEventTests
{
    [Fact]
    public void Slim_DropsNestedAndTruncatesStrings()
    {
        var ev = JsonNode.Parse("""
            { "hook_event_name": "PostToolUse", "session_id": "abc", "n": 5,
              "tool_input": { "file_path": "x" }, "tool_response": [ 1, 2 ] }
            """)!.AsObject();
        ev["message"] = new string('m', 100_000);

        var slim = (JsonObject)HookEvent.Slim(ev)!;
        Assert.Equal("PostToolUse", (string?)slim["hook_event_name"]);
        Assert.Equal("abc", (string?)slim["session_id"]);
        Assert.Equal(5, (int)slim["n"]!);
        Assert.False(slim.ContainsKey("tool_input"));
        Assert.False(slim.ContainsKey("tool_response"));
        Assert.Equal(HookEvent.MaxStringLength, ((string)slim["message"]!).Length);
        Assert.True(Encoding.UTF8.GetByteCount(slim.ToJsonString()) < LocalApiServer.MaxMessageBytes);
    }
}

/// <summary>Настоящий канал со своим именем (не мешает запущенной пилюле).</summary>
public sealed class LocalApiServerTests : IDisposable
{
    private readonly string _pipe = "DynamicIsland.Tests." + Guid.NewGuid().ToString("N");
    private readonly LocalApiServer _server;
    private readonly TaskCompletionSource<JsonElement> _received = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public LocalApiServerTests()
    {
        _server = new LocalApiServer(_pipe, TimeSpan.FromSeconds(2));
        _server.MessageReceived += m => _received.TrySetResult(m);
        _server.Start();
    }

    public void Dispose() => _server.Dispose();

    private NamedPipeClientStream Connect()
    {
        var c = new NamedPipeClientStream(".", _pipe, PipeDirection.Out, PipeOptions.CurrentUserOnly);
        c.Connect(2000);
        return c;
    }

    private static void Write(Stream s, string text)
    {
        var b = Encoding.UTF8.GetBytes(text);
        s.Write(b, 0, b.Length);
        s.Flush();
    }

    [Fact]
    public async Task SilentClient_DoesNotBlockOthers()
    {
        using var silent = Connect(); // подключился и молчит

        using (var c = Connect())
            Write(c, "{\"type\":\"notify\",\"title\":\"ok\"}");

        // Таймаут чтения 2 с: если бы второе подключение ждало первое, сообщение пришло бы позже
        var done = await Task.WhenAny(_received.Task, Task.Delay(1500));
        Assert.Same(_received.Task, done);
        Assert.Equal("ok", (await _received.Task).GetProperty("title").GetString());
    }

    [Fact]
    public async Task OversizedMessage_IsDropped_ServerKeepsWorking()
    {
        using (var c = Connect())
        {
            try { Write(c, "{\"title\":\"" + new string('x', LocalApiServer.MaxMessageBytes * 2) + "\"}"); }
            catch (IOException) { } // сервер закрыл канал, не дочитав
        }
        using (var c = Connect())
            Write(c, "{\"type\":\"notify\",\"title\":\"small\"}");

        var done = await Task.WhenAny(_received.Task, Task.Delay(3000));
        Assert.Same(_received.Task, done);
        Assert.Equal("small", (await _received.Task).GetProperty("title").GetString());
    }
}
