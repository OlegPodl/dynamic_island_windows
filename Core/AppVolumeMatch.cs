using System;
using System.Collections.Generic;
using System.Linq;

namespace DynamicIsland.Core;

/// <summary>Процесс, у которого есть аудиосессия WASAPI. Root* — корень цепочки родителей (у браузеров звук играет дочерний процесс).</summary>
internal readonly record struct AudioProc(int Pid, string Exe, int RootPid, string RootExe, string? PackageFamily);

/// <summary>
/// какие аудиосессии принадлежат приложению текущего медиа-сеанса (SMTC SourceAppUserModelId).
/// Чистая логика, без COM: тестируется на списках.
/// </summary>
internal static class AppVolumeMatch
{
    // AUMID браузеров не равен имени exe: SMTC отдаёт короткие идентификаторы
    private static readonly Dictionary<string, string> BrowserAumid = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Chrome"] = "chrome",
        ["MSEdge"] = "msedge",
        ["Brave"] = "brave",
        ["BraveSoftware.Brave-Browser"] = "brave",
        ["Opera"] = "opera",
        ["OperaGX"] = "opera",
        ["Vivaldi"] = "vivaldi",
        ["Yandex"] = "browser",
        ["YandexBrowser"] = "browser",
        ["308046B0AF4A39CB"] = "firefox",
        ["Firefox"] = "firefox",
    };

    // Классические приложения с AUMID вида reverse-DNS (задаётся приложением, у окна и процесса его нет): имя exe другое.
    // Яндекс Музыка: SMTC отдаёт "ru.yandex.desktop.music", процесс — "Яндекс Музыка.exe" (Electron, звук в дочернем процессе).
    private static readonly Dictionary<string, string[]> KnownAumidExe = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ru.yandex.desktop.music"] = new[] { "яндекс музыка", "yandexmusic", "yandex music" },
    };

    /// <summary>Известные имена exe (без расширения, нижним регистром) для AUMID, не равного имени exe; пусто — AUMID не из таблицы.</summary>
    internal static IReadOnlyList<string> KnownExeStems(string aumid) =>
        KnownAumidExe.TryGetValue((aumid ?? "").Trim(), out var l) ? l : Array.Empty<string>();

    /// <summary>Имя exe без расширения, нижним регистром; пустая строка — AUMID не даёт имени (упакованное приложение).</summary>
    internal static string ExeStem(string aumid)
    {
        var a = (aumid ?? "").Trim();
        if (a.Length == 0 || a.Contains('!')) return "";
        if (BrowserAumid.TryGetValue(a, out var b)) return b;
        // Путь/имя вида "C:\...\Spotify.exe" или "Spotify.exe"
        var slash = a.LastIndexOfAny(new[] { '\\', '/' });
        if (slash >= 0) a = a[(slash + 1)..];
        if (a.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) a = a[..^4];
        return a.ToLowerInvariant();
    }

    /// <summary>16 шестнадцатеричных знаков, не из таблицы браузеров: хэш установки, по нему нельзя узнать exe.</summary>
    internal static bool IsHashAumid(string aumid)
    {
        var a = (aumid ?? "").Trim();
        return a.Length == 16 && a.All(Uri.IsHexDigit) && !BrowserAumid.ContainsKey(a);
    }

    /// <summary>Имя exe (без расширения, нижним регистром) для стебля из полного имени/пути процесса.</summary>
    internal static string StemOfExe(string exe) => Stem(exe);

    /// <summary>Package family name из AUMID "Family!App"; null — это не упакованное приложение.</summary>
    internal static string? PackageFamily(string aumid)
    {
        var a = (aumid ?? "").Trim();
        int i = a.IndexOf('!');
        return i > 0 ? a[..i] : null;
    }

    private static string Stem(string exe)
    {
        var e = (exe ?? "").Trim();
        if (e.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) e = e[..^4];
        return e.ToLowerInvariant();
    }

    /// <summary>Подходят ли процесс или корень его цепочки под AUMID.</summary>
    internal static bool Matches(string aumid, AudioProc p, string? resolvedStem = null)
    {
        // TV-175: AUMID-хэш (Firefox/Chromium со своей установкой) имени exe не даёт — стебель взят из окна с этим AUMID
        if (!string.IsNullOrEmpty(resolvedStem) && IsHashAumid(aumid))
            return Stem(p.Exe) == resolvedStem || Stem(p.RootExe) == resolvedStem;

        var pf = PackageFamily(aumid);
        if (pf != null)
            return string.Equals(p.PackageFamily, pf, StringComparison.OrdinalIgnoreCase);

        var known = KnownExeStems(aumid);
        if (known.Count > 0)
            return known.Contains(Stem(p.Exe)) || known.Contains(Stem(p.RootExe));

        var stem = ExeStem(aumid);
        if (stem.Length == 0) return false;
        // Сам процесс или корень цепочки: у Chrome/Edge звук в дочернем процессе, корень — chrome.exe
        return Stem(p.Exe) == stem || Stem(p.RootExe) == stem;
    }

    /// <summary>
    /// Результат IAudioSessionControl2.GetProcessId: S_OK и S_FALSE (1, сессия многопроцессная — pid начального процесса) — успех;
    /// FAILED (hr &lt; 0) и нулевой pid (системные звуки) — сессию пропускаем. WinRT MediaPlayer даёт именно S_FALSE.
    /// </summary>
    internal static int? PidFromHr(int hr, uint pid) => hr >= 0 && pid != 0 ? (int)pid : null;

    /// <summary>Подмножество сессий приложения. Пусто — приложение сейчас ничего не воспроизводит через WASAPI.</summary>
    internal static List<T> Pick<T>(string aumid, IEnumerable<T> sessions, Func<T, AudioProc> proc) =>
        string.IsNullOrWhiteSpace(aumid) ? new List<T>() : sessions.Where(s => Matches(aumid, proc(s))).ToList();

    /// <summary>Громкость приложения из нескольких сессий (у браузера их несколько): самая громкая, как слышит человек.</summary>
    internal static float Combine(IReadOnlyList<float> volumes) => volumes.Count == 0 ? 0f : Math.Clamp(volumes.Max(), 0f, 1f);

    /// <summary>Строка журнала про привязку громкости: приложение (AUMID) и результат. Одна на попытку привязки, без опроса.</summary>
    internal static string AttachLine(string aumid, bool ok) => $"volume attach app={aumid} ok={ok}";

    /// <summary>Уровень звука приложения из пиков его сессий: самый громкий, зажатый в 0..1; мусор (NaN, отрицательное) — 0.</summary>
    internal static float CombineLevel(IReadOnlyList<float> peaks)
    {
        float max = 0f;
        foreach (var p in peaks)
            if (p > max) max = p; // NaN не больше ничего — отбрасывается сама
        return Math.Clamp(max, 0f, 1f);
    }

    /// <summary>Любая сессия не заглушена — приложение слышно; заглушено, только если все заглушены (и сессии есть).</summary>
    internal static bool CombineMuted(IReadOnlyList<bool> muted) => muted.Count > 0 && muted.All(m => m);

    /// <summary>
    /// Новая громкость для всех сессий приложения при установке уровня <paramref name="target"/>:
    /// у каждой — свой относительный уровень сохраняется (самая громкая получает target, остальные пропорционально).
    /// Если все были на нуле — всем target.
    /// </summary>
    internal static float[] Scale(IReadOnlyList<float> current, float target)
    {
        target = Math.Clamp(target, 0f, 1f);
        var res = new float[current.Count];
        float max = current.Count == 0 ? 0f : current.Max();
        for (int i = 0; i < current.Count; i++)
            res[i] = max <= 0.0001f ? target : Math.Clamp(current[i] / max * target, 0f, 1f);
        return res;
    }
}
