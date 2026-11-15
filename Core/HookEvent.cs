using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DynamicIsland.Core;

/// <summary>
/// Общий код клиентов канала (DynamicIsland.exe и DynamicIsland.Hook.exe — файл подключён в оба проекта).
/// Событие хука Claude Code может быть огромным (tool_input / tool_response с содержимым файлов),
/// а пилюле нужны только короткие поля верхнего уровня. Поэтому вложенные объекты и массивы
/// отбрасываются, строки обрезаются, а всё событие укладывается в MaxEventBytes байт JSON.
/// Считаются именно байты сериализации: не-ASCII символ пишется escape-последовательностью, это 6 байт.
/// </summary>
internal static class HookEvent
{
    public const int MaxStringLength = 2000;

    /// <summary>Бюджет события. Лимит канала 64 КБ; остаток — на type, hwnd и pids конверта.</summary>
    public const int MaxEventBytes = 48 * 1024;

    /// <summary>Строки до этой длины добавляются первыми: hook_event_name, session_id, cwd не вытесняются длинными полями.</summary>
    private const int ShortString = 256;

    public static JsonNode? Slim(JsonNode? ev)
    {
        if (ev is JsonValue value)
            return value.GetValueKind() == JsonValueKind.String
                ? JsonValue.Create(Fit(Cut(value.GetValue<string>()), MaxEventBytes) ?? "")
                : value.DeepClone();
        if (ev is not JsonObject obj) return null;

        var slim = new JsonObject();
        int used = 2; // {}
        // Два прохода: сначала числа, флаги и короткие строки, затем длинные строки в оставшийся бюджет
        for (int pass = 0; pass < 2; pass++)
        {
            foreach (var (key, node) in obj)
            {
                if (node is not JsonValue v) continue; // объекты и массивы пилюле не нужны
                var str = v.GetValueKind() == JsonValueKind.String ? Cut(v.GetValue<string>()) : null;
                bool isLong = str is { Length: > ShortString };
                if (isLong != (pass == 1)) continue;

                int keyBytes = Bytes(JsonValue.Create(key)) + 2; // двоеточие и запятая
                int room = MaxEventBytes - used - keyBytes;
                JsonNode fitted;
                if (str != null)
                {
                    var s = Fit(str, room);
                    if (s == null) continue;
                    fitted = JsonValue.Create(s);
                }
                else
                {
                    fitted = v.DeepClone();
                    if (Bytes(fitted) > room) continue;
                }
                slim[key] = fitted;
                used += keyBytes + Bytes(fitted);
            }
        }
        return slim;
    }

    private static string Cut(string s) => Truncate(s, MaxStringLength);

    private static int Bytes(JsonNode? node) => Encoding.UTF8.GetByteCount(node?.ToJsonString() ?? "null");

    /// <summary>Самое длинное начало строки, чья JSON-запись занимает не больше budget байт; null — не влезает даже пустая.</summary>
    private static string? Fit(string s, int budget)
    {
        if (Bytes(JsonValue.Create(s)) <= budget) return s;
        if (budget < 2) return null;
        int lo = 0, hi = s.Length; // начало длины lo влезает, длины hi — нет
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            if (Bytes(JsonValue.Create(Truncate(s, mid))) <= budget) lo = mid; else hi = mid;
        }
        return Truncate(s, lo);
    }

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
