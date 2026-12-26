using System.IO;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv143Tests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Src(string dir, string file) =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", dir, file))).Replace("\r\n", "\n");

    [Theory]
    [InlineData(1920, 2)]
    [InlineData(960, 2)]
    [InlineData(959, 1)]
    [InlineData(800, 1)]
    public void Radius_NarrowScreenGetsOneNeighbour(double w, int r) => Assert.Equal(r, SwitcherStrip.Radius(w));

    [Theory]
    [InlineData(3, 10, 2, 1, 5)]   // в середине: по два соседа с каждой стороны
    [InlineData(0, 10, 2, 0, 4)]   // у начала лента сдвигается — не пустеет слева
    [InlineData(9, 10, 2, 5, 9)]   // у конца — так же
    [InlineData(1, 3, 2, 0, 2)]    // окон мало — все
    [InlineData(0, 1, 2, 0, 0)]
    [InlineData(5, 10, 1, 4, 6)]
    public void Visible_RangeAroundSelection(int sel, int count, int radius, int first, int last) =>
        Assert.Equal((first, last), SwitcherStrip.Visible(sel, count, radius));

    [Fact]
    public void Visible_EmptyList_IsEmptyRange() { var (f, l) = SwitcherStrip.Visible(0, 0, 2); Assert.True(l < f); }

    [Fact]
    public void Visible_AlwaysContainsSelection()
    {
        for (int count = 1; count <= 12; count++)
            for (int r = 1; r <= 2; r++)
                for (int sel = 0; sel < count; sel++)
                {
                    var (f, l) = SwitcherStrip.Visible(sel, count, r);
                    Assert.InRange(sel, f, l);
                    Assert.True(l - f + 1 <= 2 * r + 1);
                    Assert.True(f >= 0 && l < count);
                }
    }

    [Fact]
    public void Box_SelectedIsBiggest_FartherSmaller_Symmetric()
    {
        Assert.Equal((240d, 140d), SwitcherStrip.Box(0));
        Assert.True(SwitcherStrip.Box(1).W < SwitcherStrip.Box(0).W && SwitcherStrip.Box(2).W < SwitcherStrip.Box(1).W);
        Assert.Equal(SwitcherStrip.Box(-2), SwitcherStrip.Box(2));
        Assert.Equal(SwitcherStrip.Box(1), SwitcherStrip.Box(-1));
    }

    [Fact]
    public void WindowWidth_FitsAllFramesAndGaps()
    {
        // 104+150+240+150+104 + 4 промежутка по 14 + поля 24*2
        Assert.Equal(104 + 150 + 240 + 150 + 104 + 4 * 14 + 48, SwitcherStrip.WindowWidth(2));
        Assert.Equal(150 + 240 + 150 + 2 * 14 + 48, SwitcherStrip.WindowWidth(1));
    }

    [Fact]
    public void Counter_Text() => Assert.Equal("3 из 7", SwitcherStrip.Counter(2, 7));

    [Fact]
    public void Window_StripWithThemeBackgroundAccentFrameAndHint_NoTimers()
    {
        var s = Src("UI", "SwitcherWindow.cs");
        Assert.Contains("AllowsTransparency = false;", s);                       // DWM-миниатюры требуют окно без прозрачности
        Assert.Contains("Background = background;", s);                          // фон под тему, не зашитый чёрный
        Assert.DoesNotContain("0x10, 0x10, 0x10", s);
        Assert.Contains("BorderBrush = selected ? _accent : Brushes.Transparent", s); // рамка выбранного — акцент
        Assert.Contains("SwitcherStrip.Visible(_selected, _rows.Count, _radius)", s);
        Assert.Contains("SwitcherStrip.Box(i - _selected)", s);
        Assert.Contains("Tab, ← → — выбрать · Enter — перейти · Del — закрыть окно · Esc — выход", s);
        Assert.Contains("case Key.Down: case Key.Right: e.Handled = true; Step(false); break;", s);   // ←/→ листают
        Assert.Contains("case Key.Up: case Key.Left: e.Handled = true; Step(true); break;", s);
        Assert.DoesNotContain("ScrollViewer", s);
        Assert.DoesNotContain("DispatcherTimer", s);
        Assert.DoesNotContain("new Thread", s);
        Assert.DoesNotContain("SetWindowsHookEx", s);
        Assert.Contains("Visibility = hasThumb ? Visibility.Collapsed : Visibility.Visible", s);       // свёрнутому — иконка
    }

    [Fact]
    public void Island_PassesOpaqueThemeBackgroundAndAccent()
    {
        var s = Src("UI", "IslandWindow.Switcher.cs");
        Assert.Contains("SolidBackground(), Resources[\"IslandAccent\"]", s);
        Assert.Contains("Color.FromRgb(c.R, c.G, c.B)", s);                      // альфу срезаем: окно непрозрачное
    }
}

public class Tv143IconTests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Src(string dir, string file) =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", dir, file))).Replace("\r\n", "\n");

    [Fact]
    public void WantsIcon_NotForElevated() { Assert.True(SwitcherThumbs.WantsIcon(false)); Assert.False(SwitcherThumbs.WantsIcon(true)); }

    [Fact]
    public void WindowIcon_OnlyHicon_WithTimeout_WindowIconsNotDestroyed_FileIconDestroyed()
    {
        var s = Src("Interop", "WindowIcon.cs");
        Assert.Contains("SMTO_ABORTIFHUNG", s);                                   // зависшее окно не вешает переключатель
        Assert.Contains("ToImage(h, destroy: false)", s);                         // значок окна — чужой, не уничтожаем
        Assert.Contains("ToImage(info.hIcon, destroy: true)", s);                 // значок файла — наш, уничтожаем
        Assert.Contains("finally { if (destroy) DestroyIcon(hIcon); }", s);
        Assert.Contains("src.Freeze();", s);                                      // копия пикселей, без дескриптора
        Assert.Contains("GCLP_HICON", s);
        Assert.Contains("SHGFI_ICON", s);
        Assert.DoesNotContain("LoadLibrary", s);                                  // чужой код не загружаем
        Assert.DoesNotContain("ExtractIcon", s);
        Assert.DoesNotContain("Process.Start", s);
    }

    [Fact]
    public void Window_IconsOnlyForNonElevated_ClearedOnClose_DroppedOnDelete_PlacedOutsideThumbnail()
    {
        var s = Src("UI", "SwitcherWindow.cs");
        Assert.Contains("SwitcherThumbs.WantsIcon(r.Window.Elevated) ? WindowIcon.Get(", s);
        Assert.Contains("ReleaseThumbs();\n            _icons.Clear();", s);
        Assert.Contains("if (removed < _icons.Count) _icons.RemoveAt(removed);", s);
        Assert.Contains("panel.Children.Add(slot);", s);                          // значок рядом с рамкой, не внутри неё (DWM рисует поверх)
        Assert.DoesNotContain("DispatcherTimer", s);
    }
}
