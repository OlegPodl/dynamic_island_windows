using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DynamicIsland.Core;

/// <summary>Одна разрешённая команда быстрого запуска. Path — уже проверенный абсолютный путь к .exe.</summary>
public sealed record LaunchStep(string ExePath, IReadOnlyList<string> Args);

/// <summary>Команда: один или несколько шагов (TV-58). Конструктор с ExePath/Args — запись из одного шага.</summary>
public sealed record LaunchCommand(string Id, string Title, IReadOnlyList<LaunchStep> Steps)
{
    public LaunchCommand(string id, string title, string exePath, IReadOnlyList<string> args)
        : this(id, title, new[] { new LaunchStep(exePath, args) }) { }

    public string ExePath => Steps[0].ExePath;
    public IReadOnlyList<string> Args => Steps[0].Args;
}

/// <summary>
/// Список команд для быстрого запуска (TV-28) из commands.json рядом с settings.json.
/// Запускается только запись из списка и только по id: произвольной строки приложение не принимает.
/// Все проверки здесь — чистая логика (диск и ярлыки подставляются), покрыта тестами.
/// Честная граница: файл правит сам пользователь, и любой процесс того же пользователя может его
/// переписать — но тогда он и без нас может запустить что угодно. Мы лишь не даём из файла сделать
/// больше, чем «запустить этот .exe с этими аргументами»: никаких оболочек, UNC, ярлыков с аргументами.
/// </summary>
public static class CommandList
{
    public const int MaxFileBytes = 64 * 1024;
    public const int MaxCommands = 50;
    public const int MaxTitleLength = 60;
    public const int MaxArgs = 16;
    public const int MaxArgLength = 512;
    public const int MaxSteps = 8;

    private static readonly Regex IdPattern = new("^[a-z0-9_-]{1,32}$", RegexOptions.Compiled);

    /// <summary>
    /// Разбор файла. Битый JSON или не массив — пусто. Плохие записи пропускаются (по одной), хорошие остаются.
    /// </summary>
    /// <param name="resolveLink">Целевой .exe ярлыка .lnk; null — не удалось. Аргументы ярлыка не используются.</param>
    /// <param name="fileExists">Есть ли такой файл.</param>
    /// <param name="onRejected">id (или «#n») и причина — для журнала.</param>
    public static IReadOnlyList<LaunchCommand> Parse(string json, Func<string, string?> resolveLink,
        Func<string, bool> fileExists, Action<string, string>? onRejected = null)
    {
        var result = new List<LaunchCommand>();
        if (json == null || json.Length > MaxFileBytes) { onRejected?.Invoke("#file", "too big"); return result; }

        JsonDocument doc;
        try { doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 }); }
        catch (JsonException) { onRejected?.Invoke("#file", "bad json"); return result; }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Array) { onRejected?.Invoke("#file", "not an array"); return result; }

            int n = 0;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                n++;
                if (result.Count >= MaxCommands) { onRejected?.Invoke($"#{n}", "limit reached"); break; }
                var (cmd, why) = ParseOne(el, resolveLink, fileExists);
                string label = cmd?.Id ?? $"#{n}";
                if (cmd == null) { onRejected?.Invoke(label, why!); continue; }
                if (!seen.Add(cmd.Id)) { onRejected?.Invoke(label, "duplicate id"); continue; }
                result.Add(cmd);
            }
        }
        return result;
    }

    private static (LaunchCommand?, string?) ParseOne(JsonElement el, Func<string, string?> resolveLink, Func<string, bool> fileExists)
    {
        if (el.ValueKind != JsonValueKind.Object) return (null, "not an object");

        string? id = Str(el, "id"), title = Str(el, "title");
        if (id == null || !IdPattern.IsMatch(id)) return (null, "bad id");
        if (string.IsNullOrWhiteSpace(title) || title.Length > MaxTitleLength || HasControl(title)) return (null, "bad title");

        var steps = new List<LaunchStep>();
        bool hasSteps = el.TryGetProperty("steps", out var st);
        if (hasSteps)
        {
            // либо path/args, либо steps — не оба сразу
            if (el.TryGetProperty("path", out _) || el.TryGetProperty("args", out _)) return (null, "steps with path/args");
            if (st.ValueKind != JsonValueKind.Array) return (null, "steps not an array");
            foreach (var s1 in st.EnumerateArray())
            {
                if (steps.Count >= MaxSteps) return (null, "too many steps");
                if (s1.ValueKind != JsonValueKind.Object) return (null, "step not an object");
                var (step, why) = ParseStep(s1, resolveLink, fileExists);
                if (step == null) return (null, "step: " + why);
                steps.Add(step);
            }
            if (steps.Count == 0) return (null, "no steps");
        }
        else
        {
            var (step, why) = ParseStep(el, resolveLink, fileExists);
            if (step == null) return (null, why);
            steps.Add(step);
        }
        return (new LaunchCommand(id, title.Trim(), steps), null);
    }

    private static (LaunchStep?, string?) ParseStep(JsonElement el, Func<string, string?> resolveLink, Func<string, bool> fileExists)
    {
        string? path = Str(el, "path");
        if (path == null) return (null, "no path");

        var args = new List<string>();
        if (el.TryGetProperty("args", out var a))
        {
            if (a.ValueKind != JsonValueKind.Array) return (null, "args not an array");
            foreach (var x in a.EnumerateArray())
            {
                if (x.ValueKind != JsonValueKind.String) return (null, "arg not a string");
                var s = x.GetString()!;
                if (args.Count >= MaxArgs || s.Length > MaxArgLength || HasControl(s)) return (null, "bad args");
                args.Add(s);
            }
        }

        var full = NormalizeLocalPath(path);
        if (full == null) return (null, "path must be absolute local");

        // Ярлык раскрываем в целевой .exe и проверяем уже цель: Process.Start без оболочки .lnk не запустит
        if (full.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            if (!fileExists(full)) return (null, "file not found");
            var target = resolveLink(full);
            full = target == null ? null : NormalizeLocalPath(target);
            if (full == null) return (null, "link target unusable");
        }

        if (!full.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return (null, "only .exe");
        if (!fileExists(full)) return (null, "file not found");

        return (new LaunchStep(full, args), null);
    }

    /// <summary>
    /// Шаги по порядку; сбой шага (false или исключение) — в журнал, остальные идут. Возвращает число удавшихся.
    /// </summary>
    public static int RunSteps(LaunchCommand cmd, Func<LaunchStep, bool> start, Action<string> log)
    {
        int ok = 0;
        for (int i = 0; i < cmd.Steps.Count; i++)
        {
            try
            {
                if (start(cmd.Steps[i])) ok++;
                else log($"commands: {cmd.Id} step {i + 1} failed");
            }
            catch (Exception ex) { log($"commands: {cmd.Id} step {i + 1} failed: {ex.GetType().Name}"); }
        }
        return ok;
    }

    /// <summary>Абсолютный локальный путь с диском. UNC, \\?\, \\.\, потоки (:), «..» и относительные пути — null.</summary>
    internal static string? NormalizeLocalPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 260 || HasControl(path)) return null;
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal)) return null;
        if (!Path.IsPathFullyQualified(path)) return null;
        // после «C:» двоеточий быть не должно (альтернативные потоки файла)
        if (path.IndexOf(':', 2) >= 0) return null;
        if (path.Split('\\', '/').Any(p => p == "..")) return null;
        try { return Path.GetFullPath(path); }
        catch { return null; }
    }

    private static string? Str(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool HasControl(string s) => s.Any(char.IsControl);
}
