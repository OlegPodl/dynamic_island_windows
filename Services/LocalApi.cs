using System;
using System.Collections.Generic;
using System.Globalization;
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
    
    /// <summary>Больше — отбрасываем: защищает от переполнения памяти.</summary>
    public const int MaxMessageBytes = 64 * 1024;

    /// <summary>Сколько подключений обслуживается одновременно.</summary>
    public const int ServerInstances = 4;

    internal static readonly TimeSpan DefaultReadTimeout = TimeSpan.FromSeconds(2);

    private readonly CancellationTokenSource _cts = new();
    private readonly string _pipeName;
    private readonly TimeSpan _readTimeout;

    public LocalApiServer() : this(ApiClient.NewPipeName(), DefaultReadTimeout, ApiClient.PipeFilePath) { }

    private readonly string? _pipeFile; // только рабочий сервер кладёт своё имя в файл; тестовые (без файла) его не трогают

    /// <summary>Для тестов: своё имя канала, чтобы не мешать запущенной пилюле.</summary>
    internal LocalApiServer(string pipeName, TimeSpan readTimeout, string? pipeFile = null)
    {
        _pipeFile = pipeFile;
        _pipeName = pipeName;
        _readTimeout = readTimeout;
    }

    /// <summary>Вызывается в фоновом потоке.</summary>
    public event Action<JsonElement>? MessageReceived;

    public void Start()
    {
        for (int i = 0; i < ServerInstances; i++)
        {
            int index = i;
            _ = Task.Run(() => ListenAsync(index));
        }
    }

    /// <summary>FILE_FLAG_FIRST_PIPE_INSTANCE: создание не удаётся, если канал с таким именем уже занят кем-то другим.</summary>
    internal const PipeOptions FirstPipeInstance = (PipeOptions)0x00080000;

    // Первый экземпляр создаётся с FIRST_PIPE_INSTANCE, остальные ждут его: иначе чужой процесс мог бы занять имя раньше (TV-110)
    private readonly TaskCompletionSource _firstReady = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private async Task ListenAsync(int index)
    {
        if (index > 0)
        {
            try { await _firstReady.Task.WaitAsync(_cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
        bool needFirst = index == 0;
        // Каждый цикл — один экземпляр канала. Ожидание асинхронное: пока никто не пишет, поток не занят
        int failures = 0;
        while (!_cts.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = new NamedPipeServerStream(_pipeName, PipeDirection.In, ServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | (needFirst ? FirstPipeInstance : 0));
                if (needFirst)
                {
                    needFirst = false;
                    if (_pipeFile != null) ApiClient.PublishPipeName(_pipeName, _pipeFile); // клиенты находят канал, только когда он уже есть
                    _firstReady.TrySetResult();
                }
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

    public void Dispose()
    {
        _cts.Cancel();
        if (_pipeFile != null) ApiClient.UnpublishPipeName(_pipeName, _pipeFile);
    }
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

    /// <summary>Больше в цепочке родителей не бывает (хук шлёт до 12): защищает UI-поток от тысяч GetProcessById.</summary>
    public const int MaxPids = 16;

    /// <summary>Откуда пришёл хук: hwnd консоли и не больше MaxPids положительных pid; мусор отбрасывается.</summary>
    public static (long Hwnd, int[]? Pids) ToClaudeOrigin(JsonElement msg)
    {
        if (msg.ValueKind != JsonValueKind.Object) return (0, null);
        long hwnd = msg.TryGetProperty("hwnd", out var h) && h.ValueKind == JsonValueKind.Number && h.TryGetInt64(out var hv)
            ? hv : 0;
        int[]? pids = null;
        if (msg.TryGetProperty("pids", out var p) && p.ValueKind == JsonValueKind.Array)
        {
            var list = new List<int>(MaxPids);
            foreach (var x in p.EnumerateArray())
            {
                if (list.Count == MaxPids) break;
                if (x.ValueKind == JsonValueKind.Number && x.TryGetInt32(out var pid) && pid > 0) list.Add(pid);
            }
            pids = list.ToArray();
        }
        return (hwnd, pids);
    }

    /// <summary>
    /// Заменяет пробелом управляющие символы, невидимые символы форматирования (категория Cf: переключатели
    /// направления текста, zero-width, BOM) и разделители строк U+2028/2029; обрезает до max символов с «…».
    /// Исключение — ZWJ между эмодзи: без него семейные и профессиональные эмодзи распадаются.
    /// </summary>
    internal static string Clean(string? s, int max, bool keepNewLines)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(Math.Min(s.Length, max + 1));
        for (int i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (c == '\n' && keepNewLines) sb.Append(c);
            else if (c == ZeroWidthJoiner && IsEmojiJoin(s, i)) sb.Append(c);
            else if (IsHidden(c)) sb.Append(' ');
            // Невидимые символы вне BMP (теги U+E0001–E007F и др.) — по кодовой точке суррогатной пары
            else if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])
                     && CharUnicodeInfo.GetUnicodeCategory(s, i) == UnicodeCategory.Format)
            {
                sb.Append(' ');
                i++;
            }
            else sb.Append(c);
        }
        return HookEvent.Truncate(sb.ToString().Trim(), max, "…");
    }

    private const char ZeroWidthJoiner = (char)0x200D, VariationSelector16 = (char)0xFE0F;

    private static bool IsHidden(char c) => char.IsControl(c) || CharUnicodeInfo.GetUnicodeCategory(c) is
        UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;

    /// <summary>ZWJ внутри эмодзи-последовательности: слева эмодзи (суррогатная пара или U+FE0F), справа эмодзи.</summary>
    private static bool IsEmojiJoin(string s, int i) =>
        i > 0 && i + 1 < s.Length
        && (char.IsLowSurrogate(s[i - 1]) || s[i - 1] == VariationSelector16)
        && (char.IsHighSurrogate(s[i + 1]) || s[i + 1] is >= (char)0x2600 and <= (char)0x27BF);
}

/// <summary>Клиентская сторона: короткий запуск exe, отправка одной строки, выход (сам клиент — Core/ApiClient).</summary>
internal static class LocalApiClient
{
    /// <summary>Хук Claude Code. Всегда возвращает 0, чтобы никогда не мешать работе Claude.</summary>
    public static int SendClaudeHook()
    {
        try
        {
            var ev = HookEvent.Slim(ReadStdinJson());
            ApiClient.Send(new JsonObject { ["type"] = "claude", ["event"] = ev }.ToJsonString());
        }
        catch
        {
            // пилюля не запущена или что-то ещё — молча выходим
        }
        return 0;
    }

    public static int SendNotify(string[] args) => ApiClient.Notify(args);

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
