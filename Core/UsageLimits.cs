using System;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DynamicIsland.Core;

/// <summary>Одно окно лимита подписки Claude: сколько израсходовано и когда сбросится.</summary>
public sealed record UsageWindow(int Percent, DateTimeOffset ResetsAt);

/// <summary>Лимиты подписки: 5-часовое и недельное окна; null — данных по окну нет.</summary>
public sealed record UsageSnapshot(UsageWindow? Hour, UsageWindow? Week)
{
    public bool IsEmpty => Hour == null && Week == null;

    /// <summary>Без окон, которые уже сбросились: их процент больше не правда.</summary>
    public UsageSnapshot? Fresh(DateTimeOffset now)
    {
        var h = Hour is { } a && a.ResetsAt > now ? a : null;
        var w = Week is { } b && b.ResetsAt > now ? b : null;
        return h == null && w == null ? null : new UsageSnapshot(h, w);
    }
}

/// <summary>
/// Лимит подписки Claude Code (TV-29). Данные приходят из statusLine на stdin (rate_limits.five_hour / seven_day)
/// и недоверенные на обоих концах: и Hook.exe, и пилюля прогоняют их через одни и те же рамки.
/// Общий файл для DynamicIsland.exe и DynamicIsland.Hook.exe.
/// </summary>
internal static class UsageLimits
{
    public const int MaxInputBytes = 64 * 1024;
    private static readonly TimeSpan MaxPast = TimeSpan.FromDays(1);
    private static readonly TimeSpan MaxFuture = TimeSpan.FromDays(8);

    /// <summary>Разбор JSON statusLine; битый или без rate_limits — null. Каждое окно проверяется отдельно.</summary>
    public static UsageSnapshot? ParseStatusJson(string? json, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > MaxInputBytes) return null;
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("rate_limits", out var rl)
                || rl.ValueKind != JsonValueKind.Object) return null;
            return Make(Window(rl, "five_hour", "used_percentage", "resets_at", now),
                        Window(rl, "seven_day", "used_percentage", "resets_at", now));
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Сообщение для канала пилюли: {"type":"usage","h":{"p":42,"r":unix},"d":{...}}.</summary>
    public static string BuildMessage(UsageSnapshot s)
    {
        var o = new JsonObject { ["type"] = "usage" };
        if (s.Hour != null) o["h"] = Node(s.Hour);
        if (s.Week != null) o["d"] = Node(s.Week);
        return o.ToJsonString();
    }

    /// <summary>Разбор сообщения канала в пилюле — с теми же рамками, что и в Hook.exe (канал открыт любому процессу пользователя).</summary>
    public static UsageSnapshot? FromMessage(JsonElement msg, DateTimeOffset now) =>
        msg.ValueKind != JsonValueKind.Object ? null
            : Make(Window(msg, "h", "p", "r", now), Window(msg, "d", "p", "r", now));

    /// <summary>Короткая строка для строки статуса Claude Code.</summary>
    public static string FormatLine(UsageSnapshot? s)
    {
        if (s == null || s.IsEmpty) return "лимит: нет данных";
        var parts = new System.Collections.Generic.List<string>(2);
        if (s.Hour != null) parts.Add($"5ч {s.Hour.Percent}%");
        if (s.Week != null) parts.Add($"7д {s.Week.Percent}%");
        return string.Join(" · ", parts);
    }

    private static UsageSnapshot? Make(UsageWindow? h, UsageWindow? d) =>
        h == null && d == null ? null : new UsageSnapshot(h, d);

    private static JsonObject Node(UsageWindow w) =>
        new() { ["p"] = w.Percent, ["r"] = w.ResetsAt.ToUnixTimeSeconds() };

    private static UsageWindow? Window(JsonElement parent, string name, string pctName, string resetName, DateTimeOffset now)
    {
        if (!parent.TryGetProperty(name, out var w) || w.ValueKind != JsonValueKind.Object) return null;
        if (!w.TryGetProperty(pctName, out var p) || p.ValueKind != JsonValueKind.Number || !p.TryGetDouble(out var pct)) return null;
        if (!w.TryGetProperty(resetName, out var r) || r.ValueKind != JsonValueKind.Number || !r.TryGetDouble(out var secs)) return null;
        if (double.IsNaN(pct) || double.IsInfinity(pct) || pct < 0 || pct > 100) return null;
        if (double.IsNaN(secs) || double.IsInfinity(secs)) return null;

        // Секунды в разумных пределах до перевода в дату: ToUnixTimeSeconds на мусоре бросил бы исключение
        var nowSecs = now.ToUnixTimeSeconds();
        if (secs < nowSecs - MaxPast.TotalSeconds || secs > nowSecs + MaxFuture.TotalSeconds) return null;

        return new UsageWindow((int)Math.Round(pct, MidpointRounding.AwayFromZero), DateTimeOffset.FromUnixTimeSeconds((long)secs));
    }
}
