using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DynamicIsland.Core;

/// <summary>Приложение из списка «Пуск»: имя для показа и id в shell:AppsFolder (AppUserModelId или путь классической программы).</summary>
public sealed record StartApp(string Name, string Id);

/// <summary>Файл или папка, найденные индексом Windows Search.</summary>
public sealed record StartFile(string Name, string Path, bool IsFolder);

/// <summary>Чистая логика поиска Start: оценка совпадения имени с запросом, запрос к индексу файлов, проверка id перед запуском.</summary>
public static class StartSearch
{
    public const int MaxQuery = 64, MaxId = 512, MaxWords = 6;

    /// <summary>0 — не подходит; больше — лучше. Регистр не важен. Несколько слов запроса: каждое должно встретиться (в начале слова — лучше, чем внутри).</summary>
    public static int Score(string? name, string? query)
    {
        var q = Norm(query);
        var n = Norm(name);
        if (q.Length == 0 || n.Length == 0) return 0;
        if (n == q) return 100;
        if (n.StartsWith(q, StringComparison.Ordinal)) return 90;
        var words = n.Split(new[] { ' ', '-', '_', '.', '(', ')' }, StringSplitOptions.RemoveEmptyEntries);
        if (words.Any(w => w.StartsWith(q, StringComparison.Ordinal))) return 70;
        if (n.Contains(q, StringComparison.Ordinal)) return 50;
        var parts = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 1 && parts.All(p => n.Contains(p, StringComparison.Ordinal))) return 40;
        if (q.Length >= 2 && q.Length <= words.Length && !q.Contains(' ') && Initials(words).StartsWith(q, StringComparison.Ordinal)) return 30; // «vsc» → Visual Studio Code
        return 0;
    }

    private static string Initials(string[] words) => new string(words.Select(w => w[0]).ToArray());

    private static string Norm(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        s = SafeText.Clean(s, MaxQuery);
        return string.Join(' ', s.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Лучшие max приложений по запросу; пустой запрос — пусто (список целиком не показываем).</summary>
    public static IReadOnlyList<StartApp> Rank(IEnumerable<StartApp> apps, string? query, int max)
    {
        if (max <= 0 || Norm(query).Length == 0) return Array.Empty<StartApp>();
        return apps.Select(a => (a, s: Score(a.Name, query))).Where(x => x.s > 0)
            .OrderByDescending(x => x.s).ThenBy(x => x.a.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(max).Select(x => x.a).ToList();
    }

    /// <summary>
    /// Запрос к индексу Windows Search: каждое слово — часть имени файла. Кавычки, звёздочки, скобки, двоеточия и прочие знаки
    /// языка запросов вырезаются: чужой текст не должен менять смысл запроса (например, дописать System.Kind или обойти фильтр).
    /// null — искать нечего.
    /// </summary>
    public static string? FileQuery(string? text)
    {
        var clean = SafeText.Clean(text, MaxQuery);
        var words = new List<string>();
        foreach (var raw in clean.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var w = new string(raw.Where(c => char.IsLetterOrDigit(c) || c is '.' or '_' or '-' or '+' or '#').ToArray());
            if (w.Length > 0) words.Add(w.Length > 40 ? w[..40] : w);
            if (words.Count == MaxWords) break;
        }
        return words.Count == 0 ? null : string.Join(" AND ", words.Select(w => $"System.FileName:~=\"{w}\""));
    }

    /// <summary>Своё и нужное пользователю: без служебных папок программ и ярлыков меню «Пуск» (те ищутся как приложения).</summary>
    public static bool IsUsefulFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 1024) return false;
        foreach (var bad in new[] { @"\AppData\", @"\Start Menu\", @"\$Recycle.Bin\", @"\node_modules\", @"\.git\" })
            if (path.Contains(bad, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    /// <summary>Только эти типы открываются из поиска напрямую: документы, картинки, звук, видео, текст. Всё остальное (программы, сценарии,
    /// оснастки, справка, ClickOnce, образы дисков, документы с макросами…) показывается в проводнике: список «опасных» расширений
    /// всегда неполон, поэтому разрешён короткий явный список, а не запрещён длинный.</summary>
    private static readonly string[] SafeExt =
    {
        ".txt", ".md", ".log", ".csv", ".json", ".xml", ".rtf", ".pdf", ".epub",
        ".docx", ".xlsx", ".pptx", ".odt", ".ods", ".odp",
        ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".svg", ".ico", ".heic", ".tif", ".tiff",
        ".mp3", ".wav", ".flac", ".ogg", ".m4a", ".aac", ".wma", ".mp4", ".mkv", ".avi", ".mov", ".webm", ".wmv", ".m4v",
    };

    /// <summary>Ярлык .lnk/.url: WinRT-запрос к индексу их не отдаёт, поэтому они ищутся отдельно, в папках Рабочего стола.</summary>
    public static bool IsShortcutFile(string? path)
    {
        var ext = System.IO.Path.GetExtension(path ?? "");
        return ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) || ext.Equals(".url", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Ярлык лежит прямо в одной из папок Рабочего стола (без вложенных): только такой запускаем двойным щелчком, сам, а не его цель.</summary>
    public static bool IsDesktopShortcut(string? path, IEnumerable<string> desktopDirs)
    {
        if (!IsShortcutFile(path) || path!.Length > 1024) return false;
        string? dir;
        try { dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path)); } catch { return false; }
        if (string.IsNullOrEmpty(dir)) return false;
        foreach (var d in desktopDirs)
        {
            if (string.IsNullOrWhiteSpace(d)) continue;
            string full;
            try { full = System.IO.Path.GetFullPath(d).TrimEnd('\\'); } catch { continue; }
            if (string.Equals(dir.TrimEnd('\\'), full, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>
    /// Ярлыки Рабочего стола по запросу (тот же Score, что у приложений; имя без .lnk/.url). Ярлык, чьё имя совпадает с приложением из меню «Пуск»
    /// (Steam-игра есть и там, и на столе), пропускаем: он уже найден как приложение.
    /// </summary>
    public static IReadOnlyList<StartFile> RankShortcuts(IEnumerable<string> paths, string? query, IEnumerable<string> appNames, int max)
    {
        if (max <= 0 || Norm(query).Length == 0) return Array.Empty<StartFile>();
        var known = new HashSet<string>(appNames.Select(Norm), StringComparer.Ordinal);
        return paths.Where(IsShortcutFile)
            .Select(p => (p, name: SafeText.Clean(System.IO.Path.GetFileNameWithoutExtension(p), 128)))
            .Where(x => x.name.Length > 0 && !known.Contains(Norm(x.name)))
            .Select(x => (x.p, x.name, s: Score(x.name, query))).Where(x => x.s > 0)
            .OrderByDescending(x => x.s).ThenBy(x => x.name, StringComparer.CurrentCultureIgnoreCase)
            .Take(max).Select(x => new StartFile(x.name, x.p, false)).ToList();
    }

    /// <summary>Можно ли открыть файл двойным щелчком из поиска (ShellExecute). Нет — только «показать в папке».</summary>
    public static bool IsSafeToOpen(string? path)
    {
        var ext = System.IO.Path.GetExtension(path ?? "");
        return ext.Length > 0 && SafeExt.Contains(ext, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Годится ли id для запуска через explorer shell:AppsFolder\id. id берётся только из списка оболочки, но и там отсекаем кавычки,
    /// управляющие и невидимые знаки: в аргумент explorer не должно попасть ничего лишнего. Пробелы допустимы (пути классических программ).
    /// </summary>
    public static bool IsLaunchableId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > MaxId) return false;
        foreach (var c in id)
            if (char.IsControl(c) || c is '"' or '`' || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.Format) return false;
        return true;
    }

    /// <summary>Аргумент explorer для запуска; null, если id не годится.</summary>
    public static string? LaunchArgument(string? id) => IsLaunchableId(id) ? "\"shell:AppsFolder\\" + id + "\"" : null;
}

/// <summary>
/// Снимок списка (ярлыки Рабочего стола) на время набора запроса: пока поиск идёт с паузами не дольше <see cref="IdleMs"/>, диск не читаем;
/// пауза дольше (окно закрыли и открыли снова) — прочитаем заново. Без таймеров и слежения: проверка возраста — только на самом запросе.
/// </summary>
public sealed class IdleSnapshot<T>
{
    public const long IdleMs = 5000;
    private readonly Func<IReadOnlyList<T>> _load;
    private IReadOnlyList<T>? _items;
    private long _lastUse;

    public IdleSnapshot(Func<IReadOnlyList<T>> load) { _load = load; }

    public IReadOnlyList<T> Get(long nowMs)
    {
        lock (this)
        {
            if (_items == null || nowMs - _lastUse > IdleMs) _items = _load();
            _lastUse = nowMs;
            return _items;
        }
    }
}
