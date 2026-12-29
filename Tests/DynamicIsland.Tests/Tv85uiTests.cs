using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>рамка выделения → текст в буфер мимо историй, в пилюле только подтверждение.</summary>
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
    public void RecognizedText_GoesOnlyToOrdinaryClipboard() // намеренно: виден в истории пилюли и в Win+V
    {
        var w = Src("UI", "IslandWindow.ScreenText.cs");
        Assert.Contains("ClipboardNative.WriteText(_hwnd, result.Text)", w);
        Assert.Equal(1, w.Split("result.Text").Length - 1); // ни в тост, ни в журнал
        Assert.DoesNotContain("ex.Message", w);
        Assert.DoesNotContain("PrivateMarks", Src("Interop", "ClipboardNative.cs"));
    }

    [Fact]
    public void Hotkey_DefaultAndOldSettings()
    {
        Assert.Equal("Win+Alt+O", new AppSettings().ScreenTextHotkey);
        Assert.Equal(HotkeyGesture.ScreenTextDefault, HotkeyGesture.Parse(HotkeyGesture.ScreenTextDefaultText));
        Assert.NotEqual(HotkeyGesture.Default, HotkeyGesture.ScreenTextDefault);
        Assert.Equal("Win+Alt+O", AppSettings.FromJson("{\"ToggleHotkey\":\"Win+Alt+I\"}").ScreenTextHotkey);
        Assert.Equal("", AppSettings.FromJson("{\"ScreenTextHotkey\":null}").ScreenTextHotkey);
        Assert.Equal("", AppSettings.FromJson("{\"ScreenTextHotkey\":\"\"}").ScreenTextHotkey);
    }

    [Fact]
    public void Hotkey_SecondRegistration_OwnId_StartsOverlay_SuspendedTogether()
    {
        var a = Src("App.xaml.cs");
        Assert.Contains("GlobalHotkey.ScreenTextId);", a);
        Assert.Contains("_textHotkey.Pressed += () => { UseStats?.Hit(\"hotkey:screentext\"); _island?.StartScreenText(); };", a); // + счётчик использования (TV-169)
        Assert.Contains("_textHotkey.Set(HotkeyGesture.Parse(Settings.ScreenTextHotkey));", a);
        Assert.Contains("_textHotkey?.Dispose();", a);
        Assert.Contains("public void SuspendHotkey() { _hotkey?.Suspend(); _textHotkey?.Suspend(); _micHotkey?.Suspend(); _playHotkey?.Suspend(); _nextHotkey?.Suspend(); _prevHotkey?.Suspend(); _startHotkey?.Suspend(); _switcherHotkey?.Suspend(); }", a);
        var g = Src("Services", "GlobalHotkey.cs");
        Assert.Contains("wParam.ToInt32() == _id", g);
        Assert.Contains("RegisterHotKey(_hwnd, _id,", g);
    }

    [Fact]
    public void Settings_ChangeHotkey_AndRefuseDuplicate()
    {
        var c = Src("UI", "SettingsWindow.xaml.cs");
        Assert.Contains("if (TakenByOther(gesture, _capturingSlot)) return;", c);
        Assert.Contains("if (!TakenByOther(gesture, slot)) Assign(slot, gesture);", c);
        Assert.Contains("if (slot == HotkeySlot.Text) App.SetTextHotkey(gesture);", c);
        var x = Src("UI", "SettingsWindow.xaml");
        Assert.Contains("x:Name=\"TextHotkeyButton\"", x);
        Assert.Contains("Click=\"TextHotkeyOff_Click\"", x);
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
