using System;
using System.Collections.Generic;
using System.Linq;

namespace DynamicIsland.Core;

/// <summary>Строка результата «Пуск»-поиска для экрана: что показать и что открыть.</summary>
public sealed record StartEntry(string Title, string Sub, bool IsApp, bool IsFolder, StartApp? App, StartFile? File);

/// <summary>Сборка списка результатов и шаг выбора — без UI, чтобы проверять тестами.</summary>
public static class StartList
{
    /// <summary>Сколько всего находим (приложения + файлы) и сколько строк видно сразу: остальное — прокруткой стрелками, окно не растёт (TV-150).</summary>
    public const int MaxApps = 20, MaxFiles = 30, MaxRows = MaxApps + MaxFiles, VisibleRows = 12;

    /// <summary>Сначала приложения, затем файлы; всего не больше <paramref name="max"/>. Подпись файла — путь, папки — «Папка · путь».</summary>
    public static IReadOnlyList<StartEntry> Build(IEnumerable<StartApp> apps, IEnumerable<StartFile> files, int max = MaxRows) =>
        apps.Select(a => new StartEntry(a.Name, "Приложение", true, false, a, null))
            .Concat(files.Select(f => new StartEntry(f.Name, f.IsFolder ? "Папка · " + f.Path : f.Path, false, f.IsFolder, null, f)))
            .Take(Math.Max(0, max)).ToList();

    /// <summary>Шаг выбора по кругу; пустой список — -1.</summary>
    public static int Step(int current, int count, int delta)
    {
        if (count <= 0) return -1;
        int c = Math.Clamp(current, 0, count - 1);
        return ((c + delta) % count + count) % count;
    }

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
