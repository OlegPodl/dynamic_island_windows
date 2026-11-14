using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using DynamicIsland.Core;

namespace DynamicIsland.Services;

/// <summary>
/// Локальный API пилюли: именованный канал, в который любая программа может прислать одну JSON-строку.
///   {"type":"claude","event":{...JSON хука Claude Code...}}
///   {"type":"notify","title":"...","body":"...","app":"..."}
/// Канал доступен только на этом компьютере.
/// </summary>
public sealed class LocalApiServer : IDisposable
{
    public const string PipeName = "DynamicIsland.Api";

    private readonly CancellationTokenSource _cts = new();

    /// <summary>Вызывается в фоновом потоке.</summary>
    public event Action<JsonElement>? MessageReceived;

    public void Start() => _ = Task.Run(LoopAsync);

    private async Task LoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(PipeName, PipeDirection.In,
                    NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync(_cts.Token);

                using var reader = new StreamReader(server, Encoding.UTF8);
                var text = await reader.ReadToEndAsync();
                if (string.IsNullOrWhiteSpace(text)) continue;

                using var doc = JsonDocument.Parse(text);
                MessageReceived?.Invoke(doc.RootElement.Clone());
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Log.Write($"api: {ex.Message}");
                await Task.Delay(200);
            }
        }
    }

    public void Dispose() => _cts.Cancel();
}

/// <summary>Клиентская сторона: короткий запуск exe, отправка одной строки, выход.</summary>
internal static class LocalApiClient
{
    /// <summary>Хук Claude Code. Всегда возвращает 0, чтобы никогда не мешать работе Claude.</summary>
    public static int SendClaudeHook()
    {
        try
        {
            var ev = ReadStdinJson();
            Send(new JsonObject { ["type"] = "claude", ["event"] = ev }.ToJsonString());
        }
        catch
        {
            // пилюля не запущена или что-то ещё — молча выходим
        }
        return 0;
    }

    public static int SendNotify(string[] args)
    {
        if (args.Length < 2) return 1;
        try
        {
            Send(new JsonObject
            {
                ["type"] = "notify",
                ["title"] = args[1],
                ["body"] = args.Length > 2 ? args[2] : null,
                ["app"] = args.Length > 3 ? args[3] : null,
            }.ToJsonString());
            return 0;
        }
        catch
        {
            return 2;
        }
    }

    private static void Send(string json)
    {
        using var client = new NamedPipeClientStream(".", LocalApiServer.PipeName, PipeDirection.Out);
        client.Connect(500);
        var bytes = Encoding.UTF8.GetBytes(json);
        client.Write(bytes, 0, bytes.Length);
        client.Flush();
    }
    /// <summary>stdin как UTF-8 (Claude Code пишет UTF-8; Console.In читал бы в OEM-кодировке), без BOM.</summary>
    private static JsonNode? ReadStdinJson()
    {
        if (!Console.IsInputRedirected) return null;
        using var stdin = Console.OpenStandardInput();
        using var ms = new System.IO.MemoryStream();
        stdin.CopyTo(ms);
        var text = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length).TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
        try { return JsonNode.Parse(text); } catch { return JsonValue.Create(text); }
    }
}
