using System;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv47Tests
{
    [Fact]
    public void Lost_Then_Restored()
    {
        var t = new NetAlertTracker();
        t.Baseline(true);
        Assert.Equal(NetAlert.Lost, t.Settle(false));
        Assert.Equal(NetAlert.Restored, t.Settle(true));
    }

    [Fact]
    public void SameState_NothingToShow()
    {
        var t = new NetAlertTracker();
        t.Baseline(true);
        Assert.Null(t.Settle(true));
        t.Settle(false);
        Assert.Null(t.Settle(false)); // повтор «пропала» не показываем
    }

    [Fact]
    public void StartedOffline_RestoredIsSilent()
    {
        var t = new NetAlertTracker();
        t.Baseline(false);                // на старте сети нет — «пропала» не было
        Assert.Null(t.Settle(true));      // и «появилась» не нужна
        Assert.Equal(NetAlert.Lost, t.Settle(false));
    }

    [Fact]
    public void BaselineAgain_ForgetsPendingLost()
    {
        var t = new NetAlertTracker();
        t.Baseline(true);
        t.Settle(false);
        t.Baseline(false);                // перезапуск слежения (например, включили в настройках)
        Assert.Null(t.Settle(true));
    }

    [Fact]
    public void Debounce_IsSeveralSeconds() =>
        Assert.InRange(NetAlertTracker.Debounce.TotalSeconds, 2, 10);

    [Fact]
    public void Texts_Distinct()
    {
        var l = NetAlertTracker.Text(NetAlert.Lost);
        var r = NetAlertTracker.Text(NetAlert.Restored);
        Assert.Equal("Сеть пропала", l.Title);
        Assert.Equal("Сеть появилась", r.Title);
        Assert.NotEqual(l.Glyph, r.Glyph);
    }
}

public class Tv47RaceTests
{
    [Fact]
    public void OnlyLatestTimerActs()
    {
        var d = new DebounceGeneration();
        int a = d.Arm();
        Assert.True(d.IsCurrent(a));
        int b = d.Arm();                 // событие пришло, пока первый таймер ещё работал
        Assert.False(d.IsCurrent(a));    // старый уступает
        Assert.True(d.IsCurrent(b));     // новый — единственный, кто прочитает состояние
    }

    [Fact]
    public void GenerationsAreDistinct()
    {
        var d = new DebounceGeneration();
        Assert.NotEqual(d.Arm(), d.Arm());
    }
}

public class Tv47SettingsTests
{
    [Fact]
    public void ShowNetworkAlerts_OnByDefault()
    {
        Assert.True(new AppSettings().ShowNetworkAlerts);
        Assert.True(AppSettings.FromJson("{}").ShowNetworkAlerts);
        Assert.False(AppSettings.FromJson("{\"ShowNetworkAlerts\":false}").ShowNetworkAlerts);
    }
}
