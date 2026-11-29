using System;
using System.Collections.Generic;
using DynamicIsland.Core;
using DynamicIsland.Interop;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv65Tests
{
    private const long Ru = 0x04190419, En = 0x04090409, EnDvorak = unchecked((long)0xF0020409);

    [Fact]
    public void Describe_RuEn()
    {
        Assert.Equal(new LayoutChange(0x0419, "RU", "Русский"), KeyboardLayouts.Describe(0x0419));
        Assert.Equal(new LayoutChange(0x0409, "EN", "English"), KeyboardLayouts.Describe(0x0409));
    }

    [Fact]
    public void Describe_Unknown_HexNotEmpty()
    {
        var d = KeyboardLayouts.Describe(0x7777);
        Assert.False(string.IsNullOrEmpty(d.Short));
        Assert.False(string.IsNullOrEmpty(d.Name));
    }

    [Fact]
    public void LangId_LowWord() => Assert.Equal(0x0409, KeyboardLayouts.LangId(EnDvorak));

    [Fact]
    public void Tracker_FirstIsBaseline_ThenOnlyLanguageChanges()
    {
        var t = new LayoutTracker();
        Assert.False(t.OnSample(Ru, out _));          // отсчёт — без HUD
        Assert.False(t.OnSample(Ru, out _));
        Assert.True(t.OnSample(En, out var c));
        Assert.Equal("EN", c.Short);
        Assert.False(t.OnSample(EnDvorak, out _));    // другая раскладка того же языка — тот же EN
        Assert.False(t.OnSample(0, out _));           // окна в фокусе нет — пропуск, отсчёт не трогаем
        Assert.True(t.OnSample(Ru, out c));
        Assert.Equal("RU", c.Short);
    }

    [Fact]
    public void Tracker_Reset_NextIsBaseline()
    {
        var t = new LayoutTracker();
        t.OnSample(Ru, out _);
        t.Reset();
        Assert.False(t.OnSample(En, out _));
    }

    [Fact]
    public void Service_SamplesOnlyWhileEnabled()
    {
        long now = Ru;
        int samples = 0;
        var got = new List<LayoutChange>();
        using var s = new KeyboardLayoutService(a => a(), () => { samples++; return now; }, osHooks: false);
        s.Changed += got.Add;

        s.Sample();
        Assert.Equal(0, samples); // выключено — даже не спрашиваем ОС

        s.SetEnabled(true);       // отсчёт RU
        now = En; s.Sample();
        Assert.Equal("EN", Assert.Single(got).Short);

        s.SetEnabled(false);
        int before = samples;
        now = Ru; s.Sample();
        Assert.Equal(before, samples);
        Assert.Single(got);

        s.SetEnabled(true);       // снова отсчёт: включение HUD не показывает
        Assert.Single(got);
    }

    [Fact]
    public void Settings_DefaultOn() => Assert.True(new AppSettings().KeyboardLayoutHudEnabled);

    [Fact]
    public void Real_FocusLayout_DoesNotThrow() => FocusLayout.Current(); // в тестовом прогоне окна в фокусе может не быть — 0 допустим
}
