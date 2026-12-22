using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;

namespace DynamicIsland.Core;

/// <summary>
/// Клиент канала пилюли — общий для DynamicIsland.exe и DynamicIsland.Hook.exe (файл подключён в оба проекта),
/// чтобы два клиента не расходились по поведению и были покрыты одними тестами.
/// </summary>
internal static class ApiClient
{
    /// <summary>Имя канала с SID пользователя: у разных пользователей машины каналы разные, чужой не займёт имя (TV-110).</summary>
    public static readonly string PipeName = "DynamicIsland.Api." + CurrentSid();

    private static string CurrentSid()
    {
        try { return System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value ?? "user"; }
        catch { return "user"; }
    }

    /// <summary>
    /// Сколько ждать свободный экземпляр канала. Пилюля обслуживает 4 подключения одновременно,
    /// при всплеске хуков остальные клиенты ждут свободный экземпляр (ожидание в самом клиенте, пилюля не опрашивает).
    /// Если пилюля не запущена, ожидания нет: выходим сразу.
    /// </summary>
    public const int DefaultConnectTimeoutMs = 3000;

    public enum Result { Sent, NotRunning, Busy, Failed }

    /// <summary>Коды выхода «notify» одинаковы у обоих exe: 0 — доставлено, 1 — неверные аргументы, 2 — не доставлено.</summary>
    public const int ExitOk = 0, ExitUsage = 1, ExitNotDelivered = 2;

    /// <summary>notify "Заголовок" ["Текст"] ["Приложение"] → JSON сообщения; null — неверные аргументы.</summary>
    public static string? BuildNotify(string[] args)
    {
        if (args.Length < 2) return null;
        return new JsonObject
        {
            ["type"] = "notify",
            ["title"] = args[1],
            ["body"] = args.Length > 2 ? args[2] : null,
            ["app"] = args.Length > 3 ? args[3] : null,
        }.ToJsonString();
    }

    public static int Notify(string[] args, string? pipeName = null, int timeoutMs = DefaultConnectTimeoutMs)
    {
        pipeName ??= PipeName;
        var json = BuildNotify(args);
        if (json == null) return ExitUsage;
        var result = Send(json, pipeName, timeoutMs);
        // notify запускает человек или скрипт — потерю видно в журнале. Хуку Claude (Send без Notify) это не нужно:
        // без пилюли он писал бы строку на каждое событие. NotRunning бывает и мгновением между экземплярами канала.
        if (result == Result.NotRunning)
            Log.Write($"api client: notify not delivered, pipe {pipeName} not found (pill not running?)");
        return result == Result.Sent ? ExitOk : ExitNotDelivered;
    }

    /// <summary>Отправляет одну строку. Не бросает исключений. Неудачу из-за занятого канала пишет в журнал.</summary>
    public static Result Send(string json, string? pipeName = null, int timeoutMs = DefaultConnectTimeoutMs)
    {
        pipeName ??= PipeName;
        try
        {
            // Пилюли нет — ждать нечего, выходим сразу (иначе каждый хук тормозил бы Claude на весь таймаут).
            // Список каналов, а не WaitNamedPipe: тот отвечает «нет канала» и тогда, когда все экземпляры заняты.
            if (!PipeExists(pipeName)) return Result.NotRunning;

            // CurrentUserOnly: подключаемся только к каналу, созданному тем же пользователем (не к подменённому)
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(timeoutMs);
            var bytes = Encoding.UTF8.GetBytes(json);
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
            return Result.Sent;
        }
        catch (TimeoutException)
        {
            Log.Write($"api client: pipe busy for {timeoutMs} ms, message lost");
            return Result.Busy;
        }
        catch (Exception ex)
        {
            Log.Write($"api client: send failed: {ex.Message}");
            return Result.Failed;
        }
    }

    /// <summary>Есть ли канал с таким именем (подключение при этом не открывается и экземпляр не занимается).</summary>
    internal static bool PipeExists(string pipeName)
    {
        foreach (var path in Directory.EnumerateFiles(@"\\.\pipe\"))
            if (string.Equals(Path.GetFileName(path), pipeName, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }
}
