using System;
using System.Collections.Generic;
using System.Linq;

namespace DynamicIsland.Core;

/// <summary>Строка результата «Пуск»-поиска для экрана: что показать и что открыть.</summary>
public sealed record StartEntry(string Title, string Sub, bool IsApp, bool IsFolder, StartApp? App, StartFile? File);

/// <summary>Сборка списка результатов и шаг выбора — без UI, чтобы проверять тестами.</summary>
public static class StartList
{
    /// <summary>
    /// Приложения (в памяти) берём все подходящие до MaxApps; файлы индекса — порциями по PageFiles, следующая подгружается,
    /// когда выделение подходит к концу на LoadMargin строк (TV-150). Видно сразу VisibleRows строк — окно не растёт.
    /// </summary>
    public const int MaxApps = 500, PageFiles = 30, VisibleRows = 12, LoadMargin = 5, DebounceMs = 100;
    public const int MaxRows = int.MaxValue;

    /// <summary>Сначала приложения, затем файлы; всего не больше <paramref name="max"/>. Подпись файла — путь, папки — «Папка · путь».</summary>
    public static IReadOnlyList<StartEntry> Build(IEnumerable<StartApp> apps, IEnumerable<StartFile> files, int max = MaxRows) =>
        apps.Select(a => new StartEntry(a.Name, "Приложение", true, false, a, null))
            .Concat(files.Select(f => new StartEntry(f.Name, f.IsFolder ? "Папка · " + f.Path : f.Path, false, f.IsFolder, null, f)))
            .Take(Math.Max(0, max)).ToList();

    /// <summary>Шаг выбора; пустой список — -1. По кругу, если <paramref name="wrap"/>; иначе упирается в края (пока не всё подгружено, круг не нужен).</summary>
    public static int Step(int current, int count, int delta, bool wrap = true)
    {
        if (count <= 0) return -1;
        int c = Math.Clamp(current, 0, count - 1);
        return wrap ? ((c + delta) % count + count) % count : Math.Clamp(c + delta, 0, count - 1);
    }

    /// <summary>Пора ли подгружать следующую порцию: выдача не кончилась, ничего не грузится, выделение в последних LoadMargin строках (или список короче окна).</summary>
    public static bool NeedMore(int selected, int count, bool exhausted, bool loading) =>
        !exhausted && !loading && count > 0 && selected >= count - LoadMargin;

    /// <summary>
    /// Первая видимая строка окна из <paramref name="visible"/> строк, чтобы выделенная <paramref name="selected"/> была видна:
    /// если она уже в окне — остаёмся, выше — подтягиваем её к верху, ниже — к низу. Результат всегда в [0, count - visible].
    /// </summary>
    public static int FirstVisible(int selected, int first, int count, int visible = VisibleRows)
    {
        if (count <= visible || visible <= 0) return 0;
        int max = count - visible;
        int f = Math.Clamp(first, 0, max);
        int s = Math.Clamp(selected, 0, count - 1);
        if (s < f) f = s;
        else if (s >= f + visible) f = s - visible + 1;
        return Math.Clamp(f, 0, max);
    }
}
