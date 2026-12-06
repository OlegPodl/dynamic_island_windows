using System.Windows.Input;
using DynamicIsland.Core;
using DynamicIsland.UI;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>Дефект qa к b7c7998: при захвате сочетания в настройках терялась клавиша Win (Keyboard.Modifiers её не даёт).</summary>
public class Tv85WinKeyTests
{
    [Theory]
    [InlineData(Key.LWin)]
    [InlineData(Key.RWin)]
    public void WinHeld_IsPartOfGesture_EvenWhenModifiersOmitIt(Key win)
    {
        var mods = SettingsWindow.PressedModifiers(ModifierKeys.Alt, k => k == win);
        Assert.Equal(HotkeyGesture.ScreenTextDefault, new HotkeyGesture(mods, 'O'));
    }

    [Fact]
    public void NoWin_NotInvented()
    {
        var mods = SettingsWindow.PressedModifiers(ModifierKeys.Control | ModifierKeys.Shift, _ => false);
        Assert.Equal(HotkeyModifiers.Ctrl | HotkeyModifiers.Shift, mods);
    }
}
