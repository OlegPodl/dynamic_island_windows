using System.Text.Json;
using System.Text.Json.Nodes;

namespace DynamicIsland.Core;

/// <summary>
/// Общий код клиентов канала (DynamicIsland.exe и DynamicIsland.Hook.exe — файл подключён в оба проекта).
/// Событие хука Claude Code может быть огромным (tool_input / tool_response с содержимым файлов),
/// а пилюле нужны только короткие поля верхнего уровня. Поэтому вложенные объекты и массивы
/// отбрасываются, строки обрезаются — сообщение гарантированно влезает в лимит канала.
/// </summary>
internal static class HookEvent
{
    public const int MaxStringLength = 2000;

    public static JsonNode? Slim(JsonNode? ev)
    {
        if (ev is JsonValue value)
            return value.GetValueKind() == JsonValueKind.String
                ? JsonValue.Create(Cut(value.GetValue<string>()))
                : value.DeepClone();
        if (ev is not JsonObject obj) return null;

        var slim = new JsonObject();
        foreach (var (key, node) in obj)
        {
            if (node is not JsonValue v) continue; // объекты и массивы пилюле не нужны
            slim[key] = v.GetValueKind() == JsonValueKind.String
                ? JsonValue.Create(Cut(v.GetValue<string>()))
                : v.DeepClone();
        }
        return slim;
    }

    private static string Cut(string s) => Truncate(s, MaxStringLength);

    /// <summary>Обрезает до max символов, не разрывая суррогатную пару; ellipsis входит в max.</summary>
    public static string Truncate(string s, int max, string ellipsis = "")
    {
        if (s.Length <= max) return s;
        int n = max - ellipsis.Length;
        if (n <= 0) return ellipsis[..max];
        if (char.IsHighSurrogate(s[n - 1])) n--;
        return s[..n] + ellipsis;
    }
}
