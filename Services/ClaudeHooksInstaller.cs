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

    private static readonly string[] Events = { "UserPromptSubmit", "PostToolUse", "Notification", "Stop", "SessionEnd" };

    /// <param name="settingsPath">Путь к settings.json; по умолчанию %USERPROFILE%\.claude\settings.json.</param>
    /// <param name="command">Команда хука; по умолчанию — быстрый клиент рядом с exe.</param>
    public static int Install(string? settingsPath = null, string? command = null)
    {
        try
        {
            command ??= DefaultCommand();
            var path = settingsPath ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "settings.json");

            // settings.json может быть ссылкой на файл из dotfiles — пишем в сам файл, ссылку не заменяем
            var info = new FileInfo(path);
            if (info.Exists && info.LinkTarget != null && info.ResolveLinkTarget(returnFinalTarget: true) is { } target)
                path = target.FullName;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);

            JsonObject root = new();
            if (File.Exists(path))
            {
                var text = File.ReadAllText(path);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    JsonNode? parsed;
                    try
                    {
                        parsed = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions
                        {
                            CommentHandling = JsonCommentHandling.Skip,
                            AllowTrailingCommas = true,
                        });
                    }
                    catch (JsonException ex)
                    {
                        return Refuse(path, $"не удалось разобрать JSON ({ex.Message})");
                    }
                    if (parsed is not JsonObject obj)
                        return Refuse(path, "ожидался JSON-объект");
                    root = obj;
                }
            }

            if (!Merge(root, command, out var error))
                return Refuse(path, error!);

            // Резервная копия — только первая (исходный файл пользователя), дальше не перетираем
            var backup = path + BackupSuffix;
            if (File.Exists(path) && !File.Exists(backup))
                File.Copy(path, backup);

            WriteAtomic(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            Log.Write($"claude hooks installed into {path}: {command}");
            return Ok;
        }
        catch (Exception ex)
        {
            Log.Write($"claude hooks install failed: {ex.Message}");
            Console.Error.WriteLine($"Не удалось прописать хуки: {ex.Message}");
            return Failed;
        }
    }

    private static int Refuse(string path, string reason)
    {
        Log.Write($"claude hooks: {path}: {reason}; file left untouched");
        Console.Error.WriteLine($"{path}: {reason}; файл не изменён");
        return InvalidSettings;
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

            // убираем прошлые записи пилюли
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (IsOurEntry(list[i]))
                    list.RemoveAt(i);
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

    private static bool IsOurEntry(JsonNode? node)
    {
        var json = node?.ToJsonString() ?? "";
        return json.Contains("DynamicIsland", StringComparison.OrdinalIgnoreCase)
               && (json.Contains("claude-hook") || json.Contains("DynamicIsland.Hook", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Временный файл в той же папке, затем замена: при сбое на полпути старый файл остаётся целым.</summary>
    private static void WriteAtomic(string path, string content)
    {
        var tmp = path + TempSuffix;
        try
        {
            File.WriteAllText(tmp, content);
            File.Move(tmp, path, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); }
            catch (Exception ex) { Log.Write($"claude hooks: temp cleanup failed: {ex.Message}"); }
        }
    }
}
