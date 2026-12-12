using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>Микрофон вкл/выкл горячей клавишей: состояние, умолчания, подключение без опроса.</summary>
public class Tv96Tests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
    private static string Src(params string[] p) => File.ReadAllText(Path.Combine(p.Prepend(Root()).ToArray()));

    [Fact]
    public void State_StartsWithoutDevice_AndReportsOnlyRealChanges()
    {
        var s = new MicMuteState();
        var seen = new List<bool?>();
        s.Changed += seen.Add;
        Assert.Null(s.IsMuted);
        Assert.False(s.Update(null));      // то же — тишина
        Assert.True(s.Update(true));
        Assert.False(s.Update(true));      // повтор
        Assert.True(s.Update(false));
        Assert.True(s.Update(null));       // устройство пропало
        Assert.Equal(new bool?[] { true, false, null }, seen);
    }

    [Fact]
    public void State_DeviceSwitch_TakesRealStateOfNewDevice_NotCarriedOver()
    {
        var s = new MicMuteState();
        s.Update(true);                    // старый микрофон выключен
        Assert.True(s.Update(false));      // новый включён — показываем как есть
        Assert.False(s.IsMuted);
    }

    [Fact]
    public void Hotkey_DefaultIsWinAltU_DistinctAndValid_OldSettingsGetIt()
    {
        Assert.Equal("Win+Alt+U", new AppSettings().MicMuteHotkey);
        Assert.Equal(HotkeyGesture.MicMuteDefault, HotkeyGesture.Parse(HotkeyGesture.MicMuteDefaultText));
        Assert.NotEqual(HotkeyGesture.Default, HotkeyGesture.MicMuteDefault);
        Assert.NotEqual(HotkeyGesture.ScreenTextDefault, HotkeyGesture.MicMuteDefault);
        Assert.Equal("Win+Alt+U", AppSettings.FromJson("{\"ToggleHotkey\":\"Win+Alt+I\"}").MicMuteHotkey);
        Assert.Equal("", AppSettings.FromJson("{\"MicMuteHotkey\":null}").MicMuteHotkey);
        Assert.Equal("", AppSettings.FromJson("{\"MicMuteHotkey\":\"\"}").MicMuteHotkey);
    }

    [Fact]
    public void Wiring_OwnId_RegisterHotKeyOnly_NoKeyboardHook()
    {
        var a = Src("App.xaml.cs");
        Assert.Contains("GlobalHotkey.MicMuteId);", a);
        Assert.Contains("_hud?.ToggleMicMute()", a);
        Assert.Contains("_micHotkey.Set(HotkeyGesture.Parse(Settings.MicMuteHotkey));", a);
        Assert.Contains("_micHotkey?.Dispose();", a);
        Assert.Contains("_micHotkey?.Suspend();", a);
        Assert.Contains("_micHotkey?.Resume();", a);
        Assert.Contains("public bool SetMicHotkey(HotkeyGesture? gesture)", a);
        Assert.NotEqual(Src("Services", "GlobalHotkey.cs").Split("MicMuteId = 0x444B").Length, 1);
        Assert.DoesNotContain("SetWindowsHookEx", Src("Services", "SystemHudService.cs"));
    }

    [Fact]
    public void Service_PublishesStateOnToggle_DeviceChange_AndOutsideChange()
    {
        var h = Src("Services", "SystemHudService.cs");
        Assert.Contains("_mic.Update(capOk ? cm : null);", h);   // смена устройства: реальное состояние нового
        Assert.Contains("if (r != null) _mic.Update(r);", h);    // хоткей
        Assert.Contains("_mic.Update(m)", h);                    // изменили извне (системная кнопка, другое приложение)
        Assert.DoesNotContain("Timer", h);
    }
}
