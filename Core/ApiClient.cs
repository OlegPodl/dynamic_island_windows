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
    /// <summary>
    /// Файл с текущим именем канала (в папке пилюли в %LocalAppData%, она доступна только пользователю). Пилюля при старте
    /// придумывает случайное имя и кладёт его сюда; клиенты (пилюля с notify, Hook.exe) читают его на каждую отправку.
    /// Угадать имя нельзя, поэтому чужая учётка не может занять его заранее (TV-114; раньше имя было «DynamicIsland.Api.SID»).
    /// Тот же стендовый каталог, что у журнала, — стенд и рабочая пилюля не делят файл.
    /// </summary>
    public static string PipeFilePath => Path.Combine(Path.GetDirectoryName(Log.PathFor(BenchMode.IsOn))!, "api.pipe");

    private static readonly System.Text.RegularExpressions.Regex NameShape = new(@"\ADynamicIsland\.[0-9a-f]{32}\z");

    /// <summary>Новое случайное имя канала: 128 бит из криптографического генератора.</summary>
    public static string NewPipeName() =>
        "DynamicIsland." + Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    /// <summary>Имя канала из файла; null — файла нет или в нём не имя (пилюля не запущена, мусор). Не бросает.</summary>
    public static string? ReadPipeName(string? file = null)
    {
        try
        {
            var text = File.ReadAllText(file ?? PipeFilePath).Trim();
            return NameShape.IsMatch(text) ? text : null;
        }
        catch { return null; }
    }

    /// <summary>Записывает имя целиком (временный файл и замена): клиент не прочтёт полстроки. Не удалось — false.</summary>
    public static bool PublishPipeName(string name, string? file = null)
    {
        try
        {
            file ??= PipeFilePath;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var tmp = file + "." + Environment.ProcessId + ".tmp";
            File.WriteAllText(tmp, name);
            File.Move(tmp, file, overwrite: true);
            return true;
        }
        catch (Exception ex)
        {
            Log.Write($"api: pipe name not published: {ex.Message}");
            return false;
        }
    }

    /// <summary>Убирает файл, только если в нём ещё наше имя (запущенная позже пилюля уже записала своё).</summary>
    public static void UnpublishPipeName(string name, string? file = null)
    {
        try
        {
            file ??= PipeFilePath;
            if (ReadPipeName(file) == name) File.Delete(file);
        }
        catch { }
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
        var json = BuildNotify(args);
        if (json == null) return ExitUsage;
        pipeName ??= ReadPipeName();
        if (pipeName == null)
        {
            Log.Write("api client: notify not delivered, pill not running (no pipe name file)");
            return ExitNotDelivered;
        }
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
        pipeName ??= ReadPipeName();
        if (pipeName == null) return Result.NotRunning; // пилюля не запущена: ждать нечего
        try
        {
            // Пилюли нет — ждать нечего, выходим сразу (иначе каждый хук тормозил бы Claude на весь таймаут).
            // Список каналов, а не WaitNamedPipe: тот отвечает «нет канала» и тогда, когда все экземпляры заняты.
            if (!PipeExists(pipeName)) return Result.NotRunning;

            // CurrentUserOnly: подключаемся только к каналу, созданному тем же пользователем (не к подменённому)
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly,
                System.Security.Principal.TokenImpersonationLevel.Identification);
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
