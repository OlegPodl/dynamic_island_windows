using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>плитка «Пипетка», оверлей с образцом у курсора, клик — HEX в буфер и тост, Esc — отмена.</summary>
public class Tv68uiTests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
    private static string Src(params string[] p) => File.ReadAllText(Path.Combine(p.Prepend(Root()).ToArray()));

    [Theory]
    [InlineData(100, 100)]
    [InlineData(1900, 100)]   // у правого края
    [InlineData(100, 1060)]   // у нижнего
    [InlineData(1900, 1060)]  // в углу
    [InlineData(0, 0)]
    public void Label_NeverCoversCursor_StaysOnScreen(double cx, double cy)
    {
        const double w = 120, h = 34, aw = 1920, ah = 1080;
        var (x, y) = PickerLayout.LabelAt(cx, cy, w, h, aw, ah);
        bool covers = cx >= x && cx <= x + w && cy >= y && cy <= y + h;
        Assert.False(covers, "образец под курсором исказит GetPixel");
        Assert.True(x >= 0 && y >= 0);
        Assert.True(x + w <= aw);
        Assert.True(y + h <= ah);
    }

    [Fact]
    public void Label_DefaultBottomRight_FlipsAtEdges()
    {
        Assert.Equal((124.0, 124.0), PickerLayout.LabelAt(100, 100, 120, 34, 1920, 1080));
        var (x, y) = PickerLayout.LabelAt(1900, 1060, 120, 34, 1920, 1080);
        Assert.Equal(1900 - PickerLayout.Offset - 120, x);
        Assert.Equal(1060 - PickerLayout.Offset - 34, y);
    }

    [Fact]
    public void Overlay_ExcludedFromCapture_DimsOnlyThen_NoTimers()
    {
        var o = Src("UI", "ColorPickOverlay.cs");
        Assert.Contains("if (Native.ExcludeFromCapture(hwnd)) Background = new SolidColorBrush(Color.FromArgb(DimAlpha, 0, 0, 0));", o);
        Assert.Contains("Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));", o); // без исключения — почти прозрачный
        Assert.DoesNotContain("Timer", o);
        Assert.Contains("MouseMove += OnMove;", o);
        Assert.Contains("ColorPickerService.Peek()", o);
        Assert.DoesNotContain("CopyFromScreen", o);
        Assert.Contains("IsHitTestVisible = false", o); // образец не перехватывает мышь
        Assert.Contains("WDA_EXCLUDEFROMCAPTURE = 0x00000011", Src("Interop", "Native.cs"));
    }

    [Fact]
    public void Overlay_ClickPicksBeforeClose_EscRightClickDeactivateCancel_Once()
    {
        var o = Src("UI", "ColorPickOverlay.cs");
        Assert.Contains("MouseLeftButtonUp += (_, e) => { e.Handled = true; Finish(pick: true); };", o);
        Assert.Contains("MouseRightButtonUp += (_, e) => { e.Handled = true; Finish(pick: false); };", o);
        Assert.Contains("if (e.Key == Key.Escape) { e.Handled = true; Finish(pick: false); }", o);
        Assert.Contains("Deactivated += (_, _) => Finish(pick: false);", o);

        int f = o.IndexOf("private void Finish(bool pick)", StringComparison.Ordinal);
        var fin = o.Substring(f, o.IndexOf("\n    }", f, StringComparison.Ordinal) - f);
        int once = fin.IndexOf("if (_finished) return;", StringComparison.Ordinal);
        int pickAt = fin.IndexOf("result = PickNow();", StringComparison.Ordinal);
        int close = fin.IndexOf("if (!_closing) Close();", StringComparison.Ordinal);
        int done = fin.IndexOf("_done(result);", StringComparison.Ordinal);
        Assert.True(once >= 0 && pickAt > once && close > pickAt && done > close, "один раз; цвет до закрытия; колбэк последним");

        int closing = o.IndexOf("protected override void OnClosing", StringComparison.Ordinal);
        var cl = o.Substring(closing, 200);
        Assert.True(cl.IndexOf("_closing = true;", StringComparison.Ordinal) < cl.IndexOf("Finish(pick: false);", StringComparison.Ordinal));
    }

    [Fact]
    public void Hub_TileCollapsesThenOpens_ToastWithHex_ClosedWithPill()
    {
        var x = Src("UI", "IslandWindow.xaml");
        int row = x.IndexOf("<!-- Ряд инструментов -->", StringComparison.Ordinal);
        int end = x.IndexOf("<!-- Конец страницы инструментов -->", row, StringComparison.Ordinal);
        int tile = x.IndexOf("MouseLeftButtonUp=\"HubPicker_Click\"", row, StringComparison.Ordinal);
        Assert.True(tile > row && tile < end);

        var p = Src("UI", "IslandWindow.Picker.cs");
        Assert.Contains("e.Handled = true;", p);
        Assert.Contains("if (_picker != null) return;", p); // второй оверлей не открываем
        Assert.True(p.IndexOf("GoCompact();", StringComparison.Ordinal) < p.IndexOf("_picker.Show();", StringComparison.Ordinal));
        Assert.Contains("new ColorPickOverlay(OnPicked) { PickHwnd = _hwnd }", p);
        Assert.Contains("Title = $\"{color.Hex} скопирован\"", p);
        Assert.Contains("ClosePicker();", Src("UI", "IslandWindow.xaml.cs"));
    }
}
