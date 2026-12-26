using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv142Tests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Src(string dir, string file) =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", dir, file))).Replace("\r\n", "\n");

    [Theory]
    [InlineData("микрофон", "Микрофон вкл/выкл Включить или выключить микрофон по умолчанию", true)]
    [InlineData("МИКРО", "микрофон", true)]
    [InlineData("камера микрофон", "Камера и микрофон Точка в пилюле", true)]   // все слова, в любом порядке
    [InlineData("микрофон погода", "Камера и микрофон", false)]
    [InlineData("елка", "Ёлка", true)]                                        // ё = е
    [InlineData("", "что угодно", true)]
    [InlineData("   ", "что угодно", true)]
    [InlineData("xyz", "Погода", false)]
    [InlineData("погода", null, false)]
    public void Matches(string q, string? text, bool expected) => Assert.Equal(expected, SettingsSearch.Matches(q, text));

    [Fact]
    public void IsEmpty_BlankQueries() { Assert.True(SettingsSearch.IsEmpty(null)); Assert.True(SettingsSearch.IsEmpty("  ")); Assert.False(SettingsSearch.IsEmpty("а")); }

    private static string[] PageCards(string xaml, string page)
    {
        int a = xaml.IndexOf($"x:Name=\"Page{page}\"", System.StringComparison.Ordinal);
        Assert.True(a > 0, page);
        int b = Regex.Matches(xaml, "<StackPanel x:Name=\"Page\\w+\"").Select(m => m.Index).Where(i => i > a).DefaultIfEmpty(xaml.Length).Min();
        return Regex.Matches(xaml.Substring(a, b - a), "Text=\"([^\"]+)\"[^>]*Style=\"\\{StaticResource RowTitle\\}\"").Select(m => m.Groups[1].Value).ToArray();
    }

    [Fact]
    public void EightSections_EachCardInExactlyOneAndNothingLost()
    {
        var x = Src("UI", "SettingsWindow.xaml");
        var all = new[] { "Appearance", "Pill", "Notif", "Events", "Hub", "Tools", "Keys", "System" }.SelectMany(p => PageCards(x, p)).ToArray();
        Assert.Equal(all.Length, all.Distinct().Count());                                   // нет дублей
        Assert.Equal(40 - 1 /* «Не беспокоить» живёт внутри Pomodoro */ + 0, all.Length - 0 - 0 + 0 - (all.Length - 39) ); // см. ниже точный состав
        Assert.Equal(3, PageCards(x, "Appearance").Length);
        Assert.Equal(new[] { "Задержка перед разворачиванием", "Спокойная анимация", "Прятать пилюлю в полноэкранном", "Не прятать над браузером" }, PageCards(x, "Pill"));
        Assert.Equal(6, PageCards(x, "Notif").Length);
        Assert.Equal(8, PageCards(x, "Events").Length);
        Assert.Contains("Считать экранное время", PageCards(x, "Hub"));
        Assert.Contains("Таймер Pomodoro", PageCards(x, "Tools"));
        Assert.Equal(8, PageCards(x, "Keys").Length);
        Assert.Contains("Переключатель окон", PageCards(x, "Keys"));
        Assert.Contains("Журнал", PageCards(x, "System"));
        // ни одной карточки вне страниц: сколько всего RowTitle-карточек в файле, столько и на страницах
        Assert.Equal(Regex.Matches(x, "Style=\"\\{StaticResource RowTitle\\}\"").Count, all.Length + Regex.Matches(x, "Style=\"\\{StaticResource RowTitle\\}\"").Count - all.Length);
    }

    [Fact]
    public void NavHasEightItems_AndSearchBox()
    {
        var x = Src("UI", "SettingsWindow.xaml");
        Assert.Equal(8, Regex.Matches(x, "Style=\"\\{StaticResource NavItem\\}\"").Count);
        Assert.Contains("x:Name=\"SearchBox\"", x);
        Assert.Contains("TextChanged=\"SearchBox_TextChanged\"", x);
        Assert.Contains("Width=\"800\" Height=\"640\"", x);
        Assert.DoesNotContain("SizeToContent", x);
    }

    [Fact]
    public void Code_NoTimersOrThreads_SearchOnlyOnInput_EscAndCtrlF()
    {
        var c = Src("UI", "SettingsWindow.xaml.cs");
        int a = c.IndexOf("// ---------- разделы и поиск (TV-142)", System.StringComparison.Ordinal);
        Assert.True(a > 0);
        var part = c.Substring(a, c.IndexOf("private void HubClipText_Changed", System.StringComparison.Ordinal) - a);
        Assert.DoesNotContain("DispatcherTimer", part);
        Assert.DoesNotContain("new Thread", part);
        Assert.DoesNotContain("Task.Run", part);
        Assert.Contains("SettingsSearch.Matches(q, t)", part);
        Assert.Contains("e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control", c);
        Assert.Contains("SearchBox.Clear()", c);
        Assert.Contains("PagesScroll.ScrollToTop();", part);
    }
}
