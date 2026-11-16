using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using DynamicIsland.Core;

namespace DynamicIsland.Services;

/// <summary>
/// Прописывает хуки Claude Code в %USERPROFILE%\.claude\settings.json.
/// Повторный запуск заменяет старые записи пилюли, чужие хуки не трогает.
/// Файл пишется атомарно (временный файл рядом + замена); резервная копия
/// settings.json.bak-dynamic-island делается один раз — с исходным, ещё не тронутым пилюлей файлом.
/// Если существующий файл не читается как JSON-объект, он не перезаписывается.
/// </summary>
internal static class ClaudeHooksInstaller
{
    public const string BackupSuffix = ".bak-dynamic-island";
    private const string TempSuffix = ".tmp-dynamic-island";

    public const int Ok = 0;
    public const int Failed = 1;
    /// <summary>settings.json повреждён или неожиданной структуры — оставлен как есть.</summary>
    public const int InvalidSettings = 2;

    private const int MaxMergeAttempts = 3;

    /// <summary>Для тестов: вызывается перед заменой файла (имитация записи Claude Code в этот момент).</summary>
    internal static Action<string>? BeforeReplaceForTests;

    private static readonly string[] Events = { "UserPromptSubmit", "PostToolUse", "Notification", "Stop", "SessionEnd" };

    /// <summary>В settings.json уже есть чужой statusLine — не перезаписан.</summary>
    public const int HasOtherStatusLine = 3;

    /// <param name="settingsPath">Путь к settings.json; по умолчанию %USERPROFILE%\.claude\settings.json.</param>
    /// <param name="command">Команда хука; по умолчанию — быстрый клиент рядом с exe.</param>
    public static int Install(string? settingsPath = null, string? command = null)
    {
        string? cmd;
        try { cmd = command ?? DefaultCommand(); }
        catch (Exception ex)
        {
            Log.Write($"claude hooks install failed: {ex.Message}");
            Console.Error.WriteLine($"Не удалось прописать хуки: {ex.Message}");
            return Failed;
        }
        return Apply(settingsPath, root => Merge(root, cmd, out var error) ? (Ok, null) : (InvalidSettings, error),
            $"claude hooks installed: {cmd}");
    }

    /// <summary>
    /// Прописывает statusLine, который отправляет пилюле лимит подписки. Только если своего statusLine у пользователя нет
    /// (или он уже наш — тогда обновляется путь). Чужой не трогаем: возвращается HasOtherStatusLine.
    /// </summary>
    public static int InstallStatusLine(string? settingsPath = null, string? command = null)
    {
        string cmd;
        try { cmd = command ?? DefaultStatusLineCommand(); }
        catch (Exception ex)
        {
            Log.Write($"claude statusLine install failed: {ex.Message}");
            Console.Error.WriteLine($"Не удалось прописать statusLine: {ex.Message}");
            return Failed;
        }
        return Apply(settingsPath, root => MergeStatusLine(root, cmd), $"claude statusLine installed: {cmd}");
    }

    private static string DefaultStatusLineCommand()
    {
        var hookExe = Path.Combine(AppContext.BaseDirectory, "DynamicIsland.Hook.exe");
        var exe = File.Exists(hookExe) ? hookExe : Environment.ProcessPath ?? throw new InvalidOperationException("no process path");
        return QuotePath(exe) + " statusline";
    }

    private static int Apply(string? settingsPath, Func<JsonObject, (int Code, string? Error)> mutate, string okLog)
    {
        try
        {
            var path = settingsPath ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "settings.json");

            // settings.json может быть ссылкой на файл из dotfiles — пишем в сам файл, ссылку не заменяем
            var info = new FileInfo(path);
            if (info.Exists && info.LinkTarget != null && info.ResolveLinkTarget(returnFinalTarget: true) is { } target)
                path = target.FullName;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);

            // Claude Code может сам переписать settings.json, пока мы сливаем. Перед заменой файл перечитывается:
            // изменился — сливаем заново поверх новой версии, чтобы не потерять чужую правку (L4).
            for (int attempt = 1; attempt <= MaxMergeAttempts; attempt++)
            {
                var original = File.Exists(path) ? File.ReadAllText(path) : null;
                JsonObject root = new();
                if (!string.IsNullOrWhiteSpace(original))
                {
                    JsonNode? parsed;
                    try
                    {
                        parsed = JsonNode.Parse(original, documentOptions: new JsonDocumentOptions
                        {
                            CommentHandling = JsonCommentHandling.Skip,
                            AllowTrailingCommas = true,
                        });
                    }
                    catch (JsonException ex)
                    {
                        return Refuse(path, $"не удалось разобрать JSON ({ex.Message})", InvalidSettings);
                    }
                    if (parsed is not JsonObject obj)
                        return Refuse(path, "ожидался JSON-объект", InvalidSettings);
                    root = obj;
                }

                var (code, error) = mutate(root);
                if (code != Ok)
                    return Refuse(path, error!, code);

                // Резервная копия — только первая (исходный файл пользователя), дальше не перетираем
                var backup = path + BackupSuffix;
                if (original != null && !File.Exists(backup))
                    File.Copy(path, backup);

                if (WriteAtomic(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), original))
                {
                    Log.Write($"{okLog} -> {path}");
                    return Ok;
                }
                Log.Write($"claude settings: {path} changed while merging, retry {attempt}");
            }
            Log.Write($"claude settings: {path} keeps changing, gave up after {MaxMergeAttempts} attempts");
            Console.Error.WriteLine($"{path} всё время меняется (Claude Code пишет в него?) — попробуйте ещё раз");
            return Failed;
        }
        catch (Exception ex)
        {
            Log.Write($"claude settings write failed: {ex.Message}");
            Console.Error.WriteLine($"Не удалось записать настройки Claude: {ex.Message}");
            return Failed;
        }
    }

    /// <summary>statusLine: нет — пишем; наш — заменяем (путь мог смениться); чужой или неожиданной формы — отказ.</summary>
    internal static (int Code, string? Error) MergeStatusLine(JsonObject root, string command)
    {
        var existing = root["statusLine"];
        if (existing != null && !IsOurStatusLine(existing))
            return (HasOtherStatusLine, "уже есть свой statusLine; добавьте в его скрипт вызов DynamicIsland.Hook.exe statusline");
        root["statusLine"] = new JsonObject { ["type"] = "command", ["command"] = command };
        return (Ok, null);
    }

    internal static bool IsOurStatusLine(JsonNode? node)
    {
        if (node is not JsonObject h || (string?)h["type"] is not "command") return false;
        if (h["command"] is not JsonValue v || !v.TryGetValue<string>(out var cmd)) return false;
        return OurStatusLine.IsMatch(cmd);
    }

    private static readonly System.Text.RegularExpressions.Regex OurStatusLine = new(
        @"\A""[^""]*[/\\](DynamicIsland\.Hook\.exe|DynamicIsland\.exe)"" statusline\z",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static int Refuse(string path, string reason, int code)
    {
        Log.Write($"claude settings: {path}: {reason}; file left untouched");
        Console.Error.WriteLine($"{path}: {reason}; файл не изменён");
        return code;
    }

    private static string DefaultCommand()
    {
        // Быстрый клиент без WPF и идентичности пакета; если его нет — сам exe пилюли
        var hookExe = Path.Combine(AppContext.BaseDirectory, "DynamicIsland.Hook.exe");
        return File.Exists(hookExe)
            ? QuotePath(hookExe)
            : QuotePath(Environment.ProcessPath ?? throw new InvalidOperationException("no process path")) + " claude-hook";
    }

    /// <summary>
    /// Путь в двойных кавычках — так команда работает и в bash, и в cmd. Но bash внутри двойных кавычек
    /// раскрывает $ и обратную кавычку, а экранирование для bash сломало бы путь в cmd. Поэтому путь с такими
    /// символами не записываем вовсе: установка отказывает, хук из чужой подстановки не запустится.
    /// То же с %: cmd раскрывает %VAR% и внутри двойных кавычек.
    /// </summary>
    internal static string QuotePath(string path)
    {
        if (path.IndexOfAny(ShellExpanding) >= 0)
            throw new ArgumentException($"путь установки содержит $, % или обратную кавычку, хук небезопасен: {path}");
        return $"\"{path.Replace('\\', '/')}\"";
    }

    private static readonly char[] ShellExpanding = { '$', '`', '%' };

    /// <summary>Добавляет записи пилюли в root["hooks"]; false — структура неожиданная, трогать нельзя.</summary>
    internal static bool Merge(JsonObject root, string command, out string? error)
    {
        error = null;
        var hooksNode = root["hooks"];
        if (hooksNode != null && hooksNode is not JsonObject)
        {
            error = "\"hooks\" не объект";
            return false;
        }
        foreach (var ev in Events)
        {
            var listNode = (hooksNode as JsonObject)?[ev];
            if (listNode != null && listNode is not JsonArray)
            {
                error = $"\"hooks.{ev}\" не массив";
                return false;
            }
        }

        var hooks = hooksNode as JsonObject ?? new JsonObject();
        root["hooks"] = hooks;

        foreach (var ev in Events)
        {
            var list = hooks[ev] as JsonArray ?? new JsonArray();
            hooks[ev] = list;

            // убираем прошлые записи пилюли — только наши команды; чужие хуки в той же группе остаются
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i] is not JsonObject group || group["hooks"] is not JsonArray inner) continue;
                int before = inner.Count;
                for (int j = inner.Count - 1; j >= 0; j--)
                    if (IsOurCommand(inner[j])) inner.RemoveAt(j);
                // группа держала только наши команды — убираем её целиком (иначе останется пустая)
                if (before > 0 && inner.Count == 0) list.RemoveAt(i);
            }

            var entry = new JsonObject
            {
                ["hooks"] = new JsonArray(new JsonObject
                {
                    ["type"] = "command",
                    ["command"] = command,
                    ["timeout"] = 5,
                }),
            };
            if (ev == "PostToolUse") entry["matcher"] = "*";
            list.Add(entry);
        }
        return true;
    }

    /// <summary>
    /// Команда, которую пишет сам установщик (из любой прошлой папки установки):
    ///   "…/DynamicIsland.Hook.exe"   или   "…/DynamicIsland.exe" claude-hook
    /// Совпадение целиком, а не подстрока: хук пользователя, где путь пилюли лишь упомянут
    /// (обёртка, свои аргументы, конвейер), не наш и не удаляется (L3).
    /// </summary>
    internal static bool IsOurCommand(JsonNode? node)
    {
        if (node is not JsonObject h || (string?)h["type"] is not "command") return false;
        if (h["command"] is not JsonValue v || !v.TryGetValue<string>(out var cmd)) return false;
        return OurCommand.IsMatch(cmd);
    }

    private static readonly System.Text.RegularExpressions.Regex OurCommand = new(
        // \A и \z, а не ^ и $: $ в .NET совпадает и перед последним \n
        @"\A""[^""]*[/\\](DynamicIsland\.Hook\.exe""|DynamicIsland\.exe"" claude-hook)\z",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// Временный файл в той же папке, затем замена: при сбое на полпути старый файл остаётся целым.
    /// false — пока сливали, файл изменился (не совпал с expected), замена не сделана.
    /// File.Replace сохраняет ACL и атрибуты исходного файла (Move ставил бы права временного).
    /// Окно между последней проверкой и заменой остаётся (миллисекунды), закрыть его без блокировки
    /// файла, которую Claude Code не соблюдает, нельзя.
    /// </summary>
    private static bool WriteAtomic(string path, string content, string? expected)
    {
        var tmp = path + TempSuffix;
        try
        {
            File.WriteAllText(tmp, content);
            BeforeReplaceForTests?.Invoke(path);
            var now = File.Exists(path) ? File.ReadAllText(path) : null;
            if (now != expected) return false;
            if (now == null) File.Move(tmp, path);
            else File.Replace(tmp, path, destinationBackupFileName: null, ignoreMetadataErrors: true);
            return true;
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); }
            catch (Exception ex) { Log.Write($"claude hooks: temp cleanup failed: {ex.Message}"); }
        }
    }
}
