using System;
using System.Collections.Generic;

namespace DynamicIsland.Core;

/// <summary>
/// TV-181: запоминание громкости по приложениям (ключ — AUMID источника, нижний регистр). Чистая логика без COM.
/// Хранится в settings.json: только числа 0.01..1; не больше <see cref="MaxApps"/> приложений (старые вытесняются).
/// </summary>
internal static class AppVolumeMemory
{
    internal const int MaxApps = 50;

    internal static string Key(string? aumid) => (aumid ?? "").Trim().ToLowerInvariant();

    /// <summary>Запомнить уровень. Мусор (NaN, пустой ключ) игнорируется; уровень зажимается в 0.01..1 (ноль — это «без звука», не громкость).</summary>
    internal static void Remember(Dictionary<string, float> map, string? aumid, float level)
    {
        var k = Key(aumid);
        if (k.Length == 0 || float.IsNaN(level) || float.IsInfinity(level)) return;
        level = Math.Clamp(level, 0.01f, 1f);
        // Dictionary не хранит порядок вставки после Remove — пересобираем: обновлённое в конец, вытесняется самое давнее
        var keep = new List<KeyValuePair<string, float>>();
        foreach (var kv in map) if (kv.Key != k) keep.Add(kv);
        keep.Add(new KeyValuePair<string, float>(k, level));
        if (keep.Count > MaxApps) keep.RemoveRange(0, keep.Count - MaxApps);
        map.Clear();
        foreach (var kv in keep) map[kv.Key] = kv.Value;
    }

    /// <summary>Сохранённый уровень приложения; null — не запоминали или значение испорчено.</summary>
    internal static float? Recall(IReadOnlyDictionary<string, float>? map, string? aumid)
    {
        if (map == null) return null;
        if (!map.TryGetValue(Key(aumid), out var v) || float.IsNaN(v) || v <= 0f) return null;
        return Math.Clamp(v, 0.01f, 1f);
    }

    /// <summary>
    /// Возвращать ли запомненный уровень сессии: он есть, сессию видим впервые, и она либо только что создана (<paramref name="created"/>),
    /// либо ещё не звучит. Уже звучащую сессию при привязке не трогаем — громкость из микшера Windows не перетирается.
    /// </summary>
    internal static bool ShouldRestore(float? saved, ISet<string> seen, string sessionInstance, bool created, bool active)
    {
        if (saved == null || sessionInstance.Length == 0) return false;
        if (!seen.Add(sessionInstance)) return false;
        return created || !active;
    }

    /// <summary>Запомненный уровень для процесса новой аудиосессии: первое приложение из списка, под чей AUMID подходит процесс (или корень его цепочки). null — не наше.</summary>
    internal static float? LevelFor(IReadOnlyList<KeyValuePair<string, float>> saved, AudioProc proc)
    {
        foreach (var kv in saved)
        {
            if (float.IsNaN(kv.Value) || kv.Value <= 0f) continue;
            if (AppVolumeMatch.Matches(kv.Key, proc)) return Math.Clamp(kv.Value, 0.01f, 1f);
        }
        return null;
    }

    /// <summary>Строка журнала: слежение за новыми сессиями запущено (или нет).</summary>
    internal static string WatchLine(bool ok) => $"volume watch ok={ok}";

    /// <summary>Строка журнала: новой сессии процесса <paramref name="exe"/> возвращён запомненный уровень (только имя exe, pid и число).</summary>
    internal static string RestoreLine(string exe, int pid, float level, bool ok) =>
        $"volume restore exe={exe} pid={pid} level={level:0.00} ok={ok}";

    /// <summary>Строка журнала: новая сессия обработана, но уровень не возвращён — причина и процесс (только имена exe и pid).</summary>
    internal static string SkipLine(string reason, int pid, string exe, string rootExe) =>
        $"volume restore skip reason={reason} pid={pid} exe={exe} root={rootExe}";
}
