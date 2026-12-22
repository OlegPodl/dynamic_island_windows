using System;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using DynamicIsland.Core;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv110Tests
{
    private static JsonElement Ev(string name, string session)
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new { hook_event_name = name, session_id = session }));
        return doc.RootElement.Clone();
    }

    [Fact]
    public void Sessions_AreCapped()
    {
        var s = new ClaudeStatusService();
        for (int i = 0; i < ClaudeStatusService.MaxSessions * 3; i++) s.HandleHook(Ev("UserPromptSubmit", "id" + i));
        Assert.Equal(ClaudeStatusService.MaxSessions, s.SessionCount);
    }

    [Fact]
    public void SessionId_IsLimited()
    {
        Assert.Equal(ClaudeStatusService.MaxSessionIdLength, ClaudeStatusService.LimitSessionId(new string('x', 100000)).Length);
        Assert.Equal("default", ClaudeStatusService.LimitSessionId(null));
        Assert.Equal("abc", ClaudeStatusService.LimitSessionId("abc"));
    }

    [Fact]
    public void PipeName_ContainsUserSid()
    {
        var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value;
        Assert.Equal("DynamicIsland.Api." + sid, ApiClient.PipeName);
    }

    [Fact]
    public async Task OccupiedPipeName_IsNotServed()
    {
        var name = "DynamicIsland.Tests.Squat." + Guid.NewGuid().ToString("N");
        using var squatter = new NamedPipeServerStream(name, PipeDirection.In, LocalApiServer.ServerInstances,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var got = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var server = new LocalApiServer(name, TimeSpan.FromSeconds(2));
        server.MessageReceived += m => got.TrySetResult(m);
        server.Start();
        await Task.Delay(300);

        // Первый клиент занимает единственный экземпляр чужого сервера, второй попал бы уже на наш (если бы он был создан)
        var b = Encoding.UTF8.GetBytes("{\"type\":\"notify\",\"title\":\"x\"}");
        var clients = new System.Collections.Generic.List<NamedPipeClientStream>();
        for (int i = 0; i < 2; i++)
        {
            var c = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            try { c.Connect(500); clients.Add(c); _ = c.WriteAsync(b, 0, b.Length); } catch (TimeoutException) { }
        }
        await Task.Delay(200);
        foreach (var c in clients) c.Dispose(); // сервер читает до конца потока
        var done = await Task.WhenAny(got.Task, Task.Delay(700));
        Assert.NotSame(got.Task, done);
    }
}
