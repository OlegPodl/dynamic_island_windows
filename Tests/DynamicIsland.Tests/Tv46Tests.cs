using System;
using DynamicIsland.Core;
using DynamicIsland.Interop;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv46Tests
{
    [Fact]
    public void Caps_Toggles_FromSyncedState()
    {
        var t = new LockKeyTracker();
        t.Sync(false, false);
        Assert.True(t.OnKey(LockKeyTracker.VkCapital, false, out var ev));
        Assert.Equal(new HudEvent(HudKind.CapsLock, 100, false), ev);
        t.OnKey(LockKeyTracker.VkCapital, true, out _);
        Assert.True(t.OnKey(LockKeyTracker.VkCapital, false, out ev));
        Assert.Equal(0, ev.Percent);
    }

    [Fact]
    public void StartsFromWindowsState()
    {
        var t = new LockKeyTracker();
        t.Sync(true, true);
        Assert.True(t.OnKey(LockKeyTracker.VkNumLock, false, out var ev));
        Assert.Equal(new HudEvent(HudKind.NumLock, 0, false), ev);
    }

    [Fact]
    public void AutoRepeat_ShowsOnce()
    {
        var t = new LockKeyTracker();
        Assert.True(t.OnKey(LockKeyTracker.VkCapital, false, out _));
        Assert.False(t.OnKey(LockKeyTracker.VkCapital, false, out _));
        Assert.False(t.OnKey(LockKeyTracker.VkCapital, false, out _));
        Assert.False(t.OnKey(LockKeyTracker.VkCapital, true, out _)); // отпускание HUD не даёт
        Assert.True(t.OnKey(LockKeyTracker.VkCapital, false, out _));
    }

    [Fact]
    public void CapsAndNum_AreIndependent()
    {
        var t = new LockKeyTracker();
        Assert.True(t.OnKey(LockKeyTracker.VkCapital, false, out _));
        Assert.True(t.OnKey(LockKeyTracker.VkNumLock, false, out var ev)); // Caps ещё зажат — Num не глушится
        Assert.Equal(HudKind.NumLock, ev.Kind);
    }

    [Theory]
    [InlineData(0x41)]
    [InlineData(0x20)]
    [InlineData(0)]
    public void OtherKeys_Ignored(int vk)
    {
        var t = new LockKeyTracker();
        Assert.False(t.OnKey(vk, false, out _));
    }

    [Fact]
    public void View_TextsForLockKeys()
    {
        Assert.Equal("Caps Lock", HudView.Title(HudKind.CapsLock));
        Assert.Equal("Num Lock", HudView.Title(HudKind.NumLock));
        Assert.Equal("Вкл", HudView.Body(new HudEvent(HudKind.CapsLock, 100, false)));
        Assert.Equal("Выкл", HudView.Body(new HudEvent(HudKind.NumLock, 0, false)));
        Assert.Equal(0, HudView.Fill(new HudEvent(HudKind.CapsLock, 100, false)));
        Assert.Equal("", HudFilter.Glyph(new HudEvent(HudKind.CapsLock, 0, false)));
    }

    [Fact]
    public void Filter_HandlesLockKinds()
    {
        var f = new HudFilter();
        Assert.True(f.Accept(HudKind.NumLock, 100, false, out _));
        Assert.False(f.Accept(HudKind.NumLock, 100, false, out _));
    }

    private static byte[] Raw(uint type, ushort flags, ushort vk, int header)
    {
        var b = new byte[header + 16];
        BitConverter.GetBytes(type).CopyTo(b, 0);
        BitConverter.GetBytes(flags).CopyTo(b, header + 2);
        BitConverter.GetBytes(vk).CopyTo(b, header + 6);
        return b;
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void Parse_ReadsVkAndBreak(ushort flags, bool brk)
    {
        Assert.True(RawKeyboard.Parse(Raw(1, flags, 0x14, 24), 24, out var vk, out var isBreak));
        Assert.Equal(0x14, vk);
        Assert.Equal(brk, isBreak);
    }

    [Fact]
    public void HeaderSize_MatchesRawInputHeader()
    {
        Assert.Equal(IntPtr.Size == 8 ? 24 : 16, RawKeyboard.HeaderSize);
        // и это же значение зашито в разбор: заголовок + 16 байт RAWKEYBOARD
        Assert.True(RawKeyboard.Parse(Raw(1, 0, 0x90, RawKeyboard.HeaderSize), RawKeyboard.HeaderSize, out var vk, out _));
        Assert.Equal(0x90, vk);
    }

    [Fact]
    public void Parse_NotKeyboardOrShort_Rejected()
    {
        Assert.False(RawKeyboard.Parse(Raw(0, 0, 0x14, 24), 24, out _, out _)); // мышь
        Assert.False(RawKeyboard.Parse(new byte[10], 24, out _, out _));
    }

    [Fact]
    public void Setting_OnByDefault_AndOldFileKeepsDefault()
    {
        Assert.True(new AppSettings().LockKeysHudEnabled);
        Assert.True(AppSettings.FromJson("{\"Opacity\":0.5}").LockKeysHudEnabled);
        Assert.False(AppSettings.FromJson("{\"LockKeysHudEnabled\":false}").LockKeysHudEnabled);
    }
}
