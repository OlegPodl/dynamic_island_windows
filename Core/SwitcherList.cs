using System.Collections.Generic;
using System.Linq;

namespace DynamicIsland.Core;

/// <summary>Строка переключателя: заголовок окна и подпись (программа, состояние) — без UI, чтобы проверять тестами.</summary>
public sealed record SwitcherRow(string Title, string Sub, SwitchWindow Window);

public static class SwitcherList
{
    public static string SubOf(SwitchWindow w)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(w.ExeName)) parts.Add(w.ExeName);
        if (w.Minimized) parts.Add("свёрнуто");
        if (w.Elevated) parts.Add("от администратора");
        return string.Join(" · ", parts);
    }

    /// <summary>Пустой заголовок заменяем именем программы, чтобы строка не была пустой.</summary>
    public static IReadOnlyList<SwitcherRow> Rows(IEnumerable<SwitchWindow> windows) =>
        windows.Select(w => new SwitcherRow(string.IsNullOrWhiteSpace(w.Title) ? (string.IsNullOrWhiteSpace(w.ExeName) ? "Окно" : w.ExeName) : w.Title, SubOf(w), w)).ToList();

    /// <summary>Убрать строку после закрытия окна; выбор остаётся на соседней, пустой список — -1.</summary>
    public static int SelectionAfterRemove(int removedIndex, int newCount) =>
        newCount <= 0 ? -1 : System.Math.Clamp(removedIndex, 0, newCount - 1);
}
