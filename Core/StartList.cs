using System;
using System.Collections.Generic;
using System.Linq;

namespace DynamicIsland.Core;

/// <summary>Строка результата «Пуск»-поиска для экрана: что показать и что открыть.</summary>
public sealed record StartEntry(string Title, string Sub, bool IsApp, bool IsFolder, StartApp? App, StartFile? File);

/// <summary>Сборка списка результатов и шаг выбора — без UI, чтобы проверять тестами.</summary>
public static class StartList
{
    public const int MaxRows = 12;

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
}
