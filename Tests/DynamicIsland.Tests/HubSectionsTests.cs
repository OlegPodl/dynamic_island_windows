using System;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class HubSectionsTests
{
    [Fact]
    public void NotifClearEnabled_OnlyWhenAny()
    {
        Assert.False(HubSections.NotifClearEnabled(0));
        Assert.True(HubSections.NotifClearEnabled(1));
    }

    [Theory]
    [InlineData(0, "Уведомления")]
    [InlineData(1, "Уведомления · 1")]
    [InlineData(20, "Уведомления · 20")]
    public void NotifHeader_CountOnlyWhenAny(int n, string expected) => Assert.Equal(expected, HubSections.NotifHeader(n));

    [Theory]
    [InlineData("Банк", "Вход", "Банк · Вход")]
    [InlineData("", "Вход", "Вход")]
    [InlineData("Банк", "  ", "Банк")]
    [InlineData(" Банк ", " Вход ", "Банк · Вход")]
    public void NotifTitle_NoDanglingSeparator(string app, string title, string expected) => Assert.Equal(expected, HubSections.NotifTitle(app, title));

    [Fact]
    public void PomodoroRow_Idle() => Assert.Equal(new HubSections.PomodoroRowView("Pomodoro", "Пауза"),
        HubSections.PomodoroRow(PomodoroState.Idle, PomodoroPhase.Work, TimeSpan.FromMinutes(25)));

    [Fact]
    public void PomodoroRow_RunningWork_ShowsRemaining()
    {
        var v = HubSections.PomodoroRow(PomodoroState.Running, PomodoroPhase.Work, TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(5));
        Assert.StartsWith("Фокус · ", v.Text);
        Assert.Equal("Пауза", v.PauseLabel);
        Assert.DoesNotContain("пауза", v.Text);
    }

    [Fact]
    public void PomodoroRow_PausedBreak_OffersResume()
    {
        var v = HubSections.PomodoroRow(PomodoroState.Paused, PomodoroPhase.Break, TimeSpan.FromMinutes(3));
        Assert.StartsWith("Перерыв · ", v.Text);
        Assert.EndsWith("· пауза", v.Text);
        Assert.Equal("Продолжить", v.PauseLabel);
    }
}

public class HubClipTextSettingTests
{
    [Fact]
    public void Default_IsOn() => Assert.True(new AppSettings().ShowHubClipText);

    [Fact]
    public void RoundTrips_Off()
    {
        var s = new AppSettings { ShowHubClipText = false };
        var back = AppSettings.FromJson(s.ToJson());
        Assert.False(back.ShowHubClipText);
    }

    [Fact]
    public void Hub_OffRendersNoTextAndShrinks()
    {
        var here = System.IO.Path.GetDirectoryName(Here())!;
        var ui = System.IO.File.ReadAllText(System.IO.Path.GetFullPath(System.IO.Path.Combine(here, "..", "..", "UI", "IslandWindow.HubSections.cs")));
        Assert.Contains("if (!text) return;", ui);
        var hub = System.IO.File.ReadAllText(System.IO.Path.GetFullPath(System.IO.Path.Combine(here, "..", "..", "UI", "IslandWindow.Hub.cs")));
        Assert.Contains("HubSections.ClipTextShrink(fit.ClipText)", hub);
    }

    private static string Here([System.Runtime.CompilerServices.CallerFilePath] string p = "") => p;

    [Fact]
    public void Shrink_OnlyWhenOff()
    {
        Assert.Equal(0, HubSections.ClipTextShrink(true));
        Assert.Equal(HubSections.ClipTextHeight, HubSections.ClipTextShrink(false));
    }
}


public class HubAutoFitTests
{
    // рабочая область в DIP: высота экрана / масштаб минус панель задач (≈ 40 px физических)
    private static double Work(double px, double scale) => (px - 40) / scale;
    private const double Full = 492;

    [Theory]
    [InlineData(1080, 1.0, true, true)]
    [InlineData(1080, 2.0, true, true)]   // 500 DIP
    [InlineData(2160, 1.5, true, true)]   // 4K
    [InlineData(768, 1.0, true, true)]
    [InlineData(768, 1.25, true, true)]
    [InlineData(768, 1.5, false, true)]   // 485 − 8 − 16 = 461: без текста буфера (434) влезает
    [InlineData(768, 1.75, false, false)] // 416 − 24 = 392: ни списка, ни Pomodoro
    [InlineData(720, 1.5, false, false)]  // 453 − 24 = 429: 434 не влезает → без Pomodoro
    [InlineData(720, 1.75, false, false)]
    [InlineData(720, 1.25, true, true)]   // 544 − 24 = 520
    public void Fit_ByScreen(double px, double scale, bool clip, bool pomo)
    {
        var f = HubSections.Fit(HubSections.Available(Work(px, scale), 8), Full, true);
        Assert.Equal(clip, f.ClipText);
        Assert.Equal(pomo, f.Pomodoro);
    }

    [Fact]
    public void Fit_UserOffStaysOff_AndDropsPomodoroOnlyWhenNeeded()
    {
        Assert.Equal(new HubSections.HubFit(false, true), HubSections.Fit(440, Full, false));
        Assert.Equal(new HubSections.HubFit(false, false), HubSections.Fit(400, Full, false));
    }

    [Fact]
    public void Fit_Order_ClipFirst_ThenPomodoro()
    {
        Assert.Equal(new HubSections.HubFit(true, true), HubSections.Fit(492, Full, true));
        Assert.Equal(new HubSections.HubFit(false, true), HubSections.Fit(491, Full, true));
        Assert.Equal(new HubSections.HubFit(false, true), HubSections.Fit(434, Full, true));
        Assert.Equal(new HubSections.HubFit(false, false), HubSections.Fit(433, Full, true));
    }

    [Fact]
    public void Available_SubtractsTopOffsetAndMargin() =>
        Assert.Equal(1000 - 8 - HubSections.ScreenMargin, HubSections.Available(1000, 8));

    [Fact]
    public void Ui_UsesFit_ForSizeClipAndPomodoro()
    {
        var here = System.IO.Path.GetDirectoryName(Hr())!;
        string Src(string f) => System.IO.File.ReadAllText(System.IO.Path.GetFullPath(System.IO.Path.Combine(here, "..", "..", "UI", f)));
        var hub = Src("IslandWindow.Hub.cs");
        Assert.Contains("SystemParameters.WorkArea.Height", hub);
        Assert.Contains("- (fit.Pomodoro ? 0 : HubSections.PomodoroRowHeight)", hub);
        Assert.Contains("Math.Max(HubSections.ToolsPageMin, avail)", hub);
        var sec = Src("IslandWindow.HubSections.cs");
        Assert.Contains("bool text = ShowHubClipText && HubFit().ClipText;", sec);
        Assert.Contains("!HubFit().Pomodoro", sec);
    }

    private static string Hr([System.Runtime.CompilerServices.CallerFilePath] string p = "") => p;
}
