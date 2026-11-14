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
/// Локальный API пилюли: именованный канал, в который программа текущего пользователя может прислать одну JSON-строку.
///   {"type":"claude","event":{...JSON хука Claude Code...}}
///   {"type":"notify","title":"...","body":"...","app":"..."}
/// Канал доступен только на этом компьютере и только текущему пользователю (PipeOptions.CurrentUserOnly).
/// Несколько экземпляров сервера ждут подключения асинхронно (без потоков и опроса), поэтому молчащий
/// клиент не блокирует остальных; сообщение ограничено по размеру и времени чтения.
/// </summary>
public sealed class LocalApiServer : IDisposable
{
    public const string PipeName = "DynamicIsland.Api";

    /// <summary>Больше — отбрасываем: защищает от переполнения памяти.</summary>
    public const int MaxMessageBytes = 64 * 1024;

    /// <summary>Сколько подключений обслуживается одновременно.</summary>
    public const int ServerInstances = 4;

    internal static readonly TimeSpan DefaultReadTimeout = TimeSpan.FromSeconds(2);

    private readonly CancellationTokenSource _cts = new();
    private readonly string _pipeName;
    private readonly TimeSpan _readTimeout;

    public LocalApiServer() : this(PipeName, DefaultReadTimeout) { }

    /// <summary>Для тестов: своё имя канала, чтобы не мешать запущенной пилюле.</summary>
    internal LocalApiServer(string pipeName, TimeSpan readTimeout)
    {
        _pipeName = pipeName;
        _readTimeout = readTimeout;
    }

    /// <summary>Вызывается в фоновом потоке.</summary>
    public event Action<JsonElement>? MessageReceived;

    public void Start()
    {
        for (int i = 0; i < ServerInstances; i++)
            _ = Task.Run(ListenAsync);
    }

    private async Task ListenAsync()
    {
        // Каждый цикл — один экземпляр канала. Ожидание асинхронное: пока никто не пишет, поток не занят
        int failures = 0;
        while (!_cts.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = new NamedPipeServerStream(_pipeName, PipeDirection.In, ServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(_cts.Token).ConfigureAwait(false);
                failures = 0;
                await HandleConnectionAsync(server).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_cts.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                Log.Write($"api: {ex.Message}");
                // Постоянная ошибка (например, имя канала занято) не должна превращаться в частый опрос
                failures = Math.Min(failures + 1, 8);
                try { await Task.Delay(100 * (1 << failures), _cts.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
            finally
            {
                server?.Dispose();
            }
        }
    }

    private async Task HandleConnectionAsync(Stream stream)
    {
        string? text;
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token))
        {
            timeout.CancelAfter(_readTimeout);
            try
            {
                text = await ReadLimitedAsync(stream, MaxMessageBytes, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!_cts.IsCancellationRequested)
            {
                Log.Write($"api: read timeout ({_readTimeout.TotalSeconds:F1} s), connection dropped");
                return;
            }
        }

        if (text == null)
        {
            Log.Write($"api: message larger than {MaxMessageBytes} bytes, dropped");
            return;
        }
        if (string.IsNullOrWhiteSpace(text)) return;

        JsonElement root;
        try
        {
            using var doc = JsonDocument.Parse(text);
            root = doc.RootElement.Clone();
        }
        catch (JsonException ex)
        {
            Log.Write($"api: bad json: {ex.Message}");
            return;
        }
        MessageReceived?.Invoke(root);
    }

    /// <summary>Читает поток до конца как UTF-8. null — данных больше maxBytes (дальше не читаем).</summary>
    internal static async Task<string?> ReadLimitedAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        var buffer = new byte[Math.Min(maxBytes + 1, 16 * 1024)];
        using var ms = new MemoryStream();
        while (true)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
            if (n == 0) break;
            if (ms.Length + n > maxBytes) return null;
            ms.Write(buffer, 0, n);
        }
        return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length).TrimStart('﻿');
    }

    public void Dispose() => _cts.Cancel();
}

/// <summary>Разбор сообщений канала в элементы пилюли (чистые функции — покрыты тестами).</summary>
internal static class LocalApiMessages
{
    public const int MaxAppLength = 40;
    public const int MaxTitleLength = 200;
    public const int MaxBodyLength = 1000;

    /// <summary>Подпись, по которой видно, что уведомление прислал скрипт через API, а не само приложение.</summary>
    public const string ScriptPrefix = "Скрипт";

    /// <summary>Уведомление из {"type":"notify",...}; null — показывать нечего.</summary>
    public static IslandItem? ToNotifyItem(JsonElement msg)
    {
        if (msg.ValueKind != JsonValueKind.Object) return null;
        string? Get(string name) => msg.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() : null;

        var title = Clean(Get("title"), MaxTitleLength, keepNewLines: false);
        var body = Clean(Get("body"), MaxBodyLength, keepNewLines: true);
        var app = Clean(Get("app"), MaxAppLength, keepNewLines: false);
        if (title.Length == 0 && body.Length == 0) return null;

        return new IslandItem
        {
            // Любой локальный процесс может написать "app":"Telegram" — поэтому подпись всегда помечена
            AppName = app.Length > 0 ? $"{ScriptPrefix} · {app}" : ScriptPrefix,
            Title = title,
            Body = body.Length > 0 ? body : null,
            Glyph = "",
        };
    }

    /// <summary>Заменяет управляющие символы (и переключатели направления текста) пробелом, обрезает до max символов с «…».</summary>
    internal static string Clean(string? s, int max, bool keepNewLines)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(Math.Min(s.Length, max + 1));
        foreach (var c in s)
        {
            if (c == '\n' && keepNewLines) sb.Append(c);
            else if (char.IsControl(c) || IsBidiControl(c)) sb.Append(' ');
            else sb.Append(c);
        }
        return HookEvent.Truncate(sb.ToString().Trim(), max, "…");
    }

    private static bool IsBidiControl(char c) =>
        c is '؜' or '‎' or '‏' or (>= '‪' and <= '‮') or (>= '⁦' and <= '⁩');
}

/// <summary>Клиентская сторона: короткий запуск exe, отправка одной строки, выход.</summary>
internal static class LocalApiClient
{
    /// <summary>Хук Claude Code. Всегда возвращает 0, чтобы никогда не мешать работе Claude.</summary>
    public static int SendClaudeHook()
    {
        try
        {
            var ev = HookEvent.Slim(ReadStdinJson());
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
        // CurrentUserOnly: подключаемся только к каналу, созданному тем же пользователем (не к подменённому)
        using var client = new NamedPipeClientStream(".", LocalApiServer.PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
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
