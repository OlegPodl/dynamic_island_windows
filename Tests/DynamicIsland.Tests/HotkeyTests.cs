using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-17: сочетание «скрыть/показать», его сохранение и переключение видимости.</summary>
public class HotkeyTests
{
    [Theory]
    [InlineData("Win+Alt+I", HotkeyModifiers.Win | HotkeyModifiers.Alt, 'I')]
    [InlineData("ctrl + shift + f9", HotkeyModifiers.Ctrl | HotkeyModifiers.Shift, 0x78)]
    [InlineData("Control+Alt+0", HotkeyModifiers.Ctrl | HotkeyModifiers.Alt, '0')]
    [InlineData("Windows+Space", HotkeyModifiers.Win, 0x20)]
    [InlineData("Alt+Shift+Ctrl+Win+Z", HotkeyModifiers.Alt | HotkeyModifiers.Shift | HotkeyModifiers.Ctrl | HotkeyModifiers.Win, 'Z')]
    public void Parse_Valid(string text, HotkeyModifiers mods, int vk)
    {
        var g = HotkeyGesture.Parse(text);
        Assert.NotNull(g);
        Assert.Equal(mods, g!.Modifiers);
        Assert.Equal(vk, g.VirtualKey);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("I")]                 // без модификатора
    [InlineData("Shift+I")]           // один Shift перехватил бы ввод заглавных
    [InlineData("Ctrl+Ctrl+I")]       // повтор модификатора
    [InlineData("Ctrl+Hyper+I")]      // неизвестный модификатор
    [InlineData("Ctrl+Alt+Ы")]        // неизвестная клавиша
    [InlineData("Ctrl+Alt+")]         // пустая клавиша
    [InlineData("Ctrl++")]
    [InlineData("Ctrl+Alt")]          // нет клавиши
    public void Parse_Invalid_ReturnsNull(string? text) => Assert.Null(HotkeyGesture.Parse(text));

    [Fact]
    public void ToString_CanonicalOrder_RoundTrips()
    {
        var g = HotkeyGesture.Parse("shift+alt+win+ctrl+k")!;
        Assert.Equal("Ctrl+Win+Alt+Shift+K", g.ToString());
        Assert.Equal(g, HotkeyGesture.Parse(g.ToString()));
    }

    [Fact]
    public void Default_IsWinAltI_AndValid()
    {
        Assert.Equal(HotkeyGesture.DefaultText, HotkeyGesture.Default.ToString());
        Assert.True(HotkeyGesture.Default.IsValid);
        Assert.Equal(HotkeyGesture.Default, HotkeyGesture.Parse(HotkeyGesture.DefaultText));
    }

    [Fact]
    public void Settings_NewFile_HasDefaultHotkey()
    {
        Assert.Equal("Win+Alt+I", new AppSettings().ToggleHotkey);
    }

    [Fact]
    public void Settings_OldFileWithoutField_GetsDefault()
    {
        var s = AppSettings.FromJson("{\"Opacity\":0.5}");
        Assert.Equal(0.5, s.Opacity);
        Assert.Equal(HotkeyGesture.DefaultText, s.ToggleHotkey);
    }

    [Fact]
    public void Settings_SaveLoad_KeepsHotkey_AndDisabled()
    {
        var s = new AppSettings { ToggleHotkey = "Ctrl+Shift+F9" };
        Assert.Equal("Ctrl+Shift+F9", AppSettings.FromJson(s.ToJson()).ToggleHotkey);

        s.ToggleHotkey = ""; // выключено пользователем — не возвращаем умолчание
        Assert.Equal("", AppSettings.FromJson(s.ToJson()).ToggleHotkey);
        Assert.Null(HotkeyGesture.Parse(AppSettings.FromJson(s.ToJson()).ToggleHotkey));
    }

    [Fact]
    public void Settings_NullOrBrokenJson_Defaults()
    {
        Assert.Equal("", AppSettings.FromJson("{\"ToggleHotkey\":null}").ToggleHotkey);
        Assert.Equal(HotkeyGesture.DefaultText, AppSettings.FromJson("{broken").ToggleHotkey);
    }

    [Fact]
    public void Visibility_Toggle_FlipsAndNotifiesOnce()
    {
        var v = new PillVisibility();
        int calls = 0;
        bool last = false;
        v.Changed += h => { calls++; last = h; };

        Assert.False(v.Hidden);
        Assert.Equal("Скрыть пилюлю", v.MenuText);

        v.Toggle();
        Assert.True(v.Hidden);
        Assert.True(last);
        Assert.Equal("Показать пилюлю", v.MenuText);

        v.Set(true); // то же состояние — без события
        Assert.Equal(1, calls);

        v.Toggle();
        Assert.False(v.Hidden);
        Assert.False(last);
        Assert.Equal(2, calls);
    }
}

public class BenchModeTests
{
    [Theory]
    [InlineData("1", true)]
    [InlineData("true", true)]
    [InlineData(" TRUE ", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("0", false)]
    [InlineData("yes", false)]
    public void IsOn_ReadsVariable(string? value, bool expected) =>
        Assert.Equal(expected, BenchMode.IsOnIn(name => name == BenchMode.Variable ? value : null));

    [Fact]
    public void Variable_Name_IsStable() => Assert.Equal("DYNAMICISLAND_BENCH", BenchMode.Variable);
}

public class BenchSettingsPathTests
{
    [Fact]
    public void Bench_UsesOwnSettingsFile_NotOwners()
    {
        var owner = AppSettings.PathFor(bench: false);
        var bench = AppSettings.PathFor(bench: true);

        Assert.NotEqual(owner, bench, System.StringComparer.OrdinalIgnoreCase);
        Assert.StartsWith(System.IO.Path.GetTempPath(), bench, System.StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData), owner,
            System.StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("settings.json", owner);
    }
}

public class BenchHotkeyBlockTests
{
    [Fact]
    public void Bench_BlocksRegistration_WithVisibleReason()
    {
        var reason = DynamicIsland.Services.GlobalHotkey.BlockReason(bench: true);
        Assert.NotNull(reason);
        Assert.Contains(BenchMode.Variable, reason);
    }

    [Fact]
    public void Normal_DoesNotBlock() =>
        Assert.Null(DynamicIsland.Services.GlobalHotkey.BlockReason(bench: false));
}
