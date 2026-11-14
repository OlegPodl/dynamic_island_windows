using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using DynamicIsland.Core;

namespace DynamicIsland.Services;

/// <summary>
/// Прописывает хуки Claude Code в %USERPROFILE%\.claude\settings.json (с резервной копией).
/// Повторный запуск заменяет старые записи пилюли, чужие хуки не трогает.
/// </summary>
internal static class ClaudeHooksInstaller
{
    private static readonly string[] Events = { "UserPromptSubmit", "PostToolUse", "Notification", "Stop", "SessionEnd" };

    public static int Install()
    {
        try
        {
            // Быстрый клиент без WPF и идентичности пакета; если его нет — сам exe пилюли
            var hookExe = Path.Combine(AppContext.BaseDirectory, "DynamicIsland.Hook.exe");
            var command = File.Exists(hookExe)
                ? $"\"{hookExe.Replace('\\', '/')}\""
                : $"\"{(Environment.ProcessPath ?? throw new InvalidOperationException("no process path")).Replace('\\', '/')}\" claude-hook";

            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
            var path = Path.Combine(dir, "settings.json");
            Directory.CreateDirectory(dir);

            JsonObject root = new();
            if (File.Exists(path))
            {
                File.Copy(path, path + ".bak-dynamic-island", overwrite: true);
                var text = File.ReadAllText(path);
                if (!string.IsNullOrWhiteSpace(text))
                    root = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions
                    {
                        CommentHandling = JsonCommentHandling.Skip,
                        AllowTrailingCommas = true,
                    }) as JsonObject ?? new JsonObject();
            }

            var hooks = root["hooks"] as JsonObject ?? new JsonObject();
            root["hooks"] = hooks;

            foreach (var ev in Events)
            {
                var list = hooks[ev] as JsonArray ?? new JsonArray();
                hooks[ev] = list;

                // убираем прошлые записи пилюли
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    var json = list[i]?.ToJsonString() ?? "";
                    if (json.Contains("DynamicIsland", StringComparison.OrdinalIgnoreCase)
                        && (json.Contains("claude-hook") || json.Contains("DynamicIsland.Hook", StringComparison.OrdinalIgnoreCase)))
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

            File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            Log.Write($"claude hooks installed into {path}: {command}");
            return 0;
        }
        catch (Exception ex)
        {
            Log.Write($"claude hooks install failed: {ex.Message}");
            return 1;
        }
    }
}
