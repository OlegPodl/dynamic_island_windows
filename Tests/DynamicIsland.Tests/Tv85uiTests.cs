using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-85ui: рамка выделения → текст в буфер мимо историй, в пилюле только подтверждение.</summary>
public class Tv85uiTests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
    private static string Src(params string[] p) => File.ReadAllText(Path.Combine(p.Prepend(Root()).ToArray()));

    [Fact]
    public void Area_AnyDragDirection_NegativeCoordinates()
    {
        Assert.Equal((-300, -50, 200, 40), ScreenTextView.Area(-100, -10, -300, -50));
        Assert.Equal((10, 20, 100, 30), ScreenTextView.Area(10, 20, 110, 50));
    }

    [Theory]
    [InlineData(5, 5, 5, 5)]   // щелчок
    [InlineData(0, 0, 7, 100)]
    [InlineData(0, 0, 100, 7)]
    public void Area_TooSmall_IsCancel(double x1, double y1, double x2, double y2) =>
        Assert.Null(ScreenTextView.Area(x1, y1, x2, y2));

    [Fact]
    public void Toast_SaysWhatHappened()
    {
        Assert.Equal("Текст скопирован", ScreenTextView.Toast(ScreenTextStatus.Ok, true).Title);
        Assert.Equal("Не удалось скопировать", ScreenTextView.Toast(ScreenTextStatus.Ok, false).Title);
        Assert.Equal("Текст не найден", ScreenTextView.Toast(ScreenTextStatus.NoText, false).Title);
        Assert.Equal("Нет языка распознавания", ScreenTextView.Toast(ScreenTextStatus.NoLanguage, false).Title);
        Assert.Equal("Не удалось распознать", ScreenTextView.Toast(ScreenTextStatus.Failed, false).Title);
    }

    [Fact]
    public void RecognizedText_GoesOnlyToPrivateClipboard()
    {
        var w = Src("UI", "IslandWindow.ScreenText.cs");
        Assert.Contains("ClipboardNative.WritePrivateText(_hwnd, result.Text)", w);
        Assert.Equal(1, w.Split("result.Text").Length - 1); // ни в тост, ни в журнал
        Assert.DoesNotContain("WriteText(_hwnd", w);
        Assert.DoesNotContain("ex.Message", w);
    }

    [Fact]
    public void PrivateClipboard_MarksBeforeText_AndOurHistorySkipsIt()
    {
        var n = Src("Interop", "ClipboardNative.cs");
        var m = n[n.IndexOf("public static bool WritePrivateText", StringComparison.Ordinal)..];
        Assert.True(m.IndexOf("foreach (var name in PrivateMarks)", StringComparison.Ordinal)
                    < m.IndexOf("SetClipboardData(CF_UNICODETEXT, h)", StringComparison.Ordinal));
        Assert.Contains("\"ExcludeClipboardContentFromMonitorProcessing\", \"CanIncludeInClipboardHistory\", \"CanUploadToCloudClipboard\"", n);
        Assert.False(ClipboardHistory.ShouldCapture(true, 0));
    }

    [Fact]
    public void Hub_HasTile_AndWindowCancelsOnClose()
    {
        var x = Src("UI", "IslandWindow.xaml");
        Assert.Contains("MouseLeftButtonUp=\"HubScreenText_Click\"", x);
        Assert.Contains("AutomationProperties.AutomationId=\"HubScreenTextButton\"", x);
        Assert.Contains("CloseScreenText();", Src("UI", "IslandWindow.xaml.cs"));
        var o = Src("UI", "ScreenTextOverlay.cs");
        Assert.Contains("if (Native.ExcludeFromCapture(hwnd)) _dim.Fill", o);
        Assert.Contains("e.Key == Key.Escape", o);
        Assert.DoesNotContain("DispatcherTimer", o);
    }
}
