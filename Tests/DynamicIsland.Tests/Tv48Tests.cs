using System;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv48Tests
{
    private static readonly DateTime T0 = new(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Gate_FirstPasses_BurstSuppressed_LaterPasses()
    {
        var g = new ShotAlertGate();
        Assert.True(g.Accept(T0));
        Assert.False(g.Accept(T0.AddMilliseconds(300)));
        Assert.False(g.Accept(T0.AddSeconds(1.9)));
        Assert.True(g.Accept(T0.AddSeconds(2.1)));
    }

    [Fact]
    public void Gate_SuppressedEventDoesNotExtendWindow()
    {
        var g = new ShotAlertGate();
        g.Accept(T0);
        g.Accept(T0.AddSeconds(1.5));                // подавлено
        Assert.True(g.Accept(T0.AddSeconds(2.1)));   // окно считается от показанного, не от подавленного
    }

    [Theory]
    [InlineData("Screenshot (1).png", true)]
    [InlineData("Снимок.JPG", true)]
    [InlineData("a.jpeg", true)]
    [InlineData("a.bmp", true)]
    [InlineData("a.png.tmp", false)]
    [InlineData("a.part", false)]
    [InlineData("a.crdownload", false)]
    [InlineData("~tmp.png", false)]
    [InlineData(".hidden.png", false)]
    [InlineData("notes.txt", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsScreenshotFile(string? name, bool expected) => Assert.Equal(expected, ShotAlertGate.IsScreenshotFile(name));

    [Theory]
    [InlineData(true, true, true)]    // снимок Win+Shift+S: картинка + файловый дескриптор
    [InlineData(true, false, false)]  // картинка из браузера/редактора — не снимок экрана
    [InlineData(false, true, false)]  // скопированный файл без картинки
    [InlineData(false, false, false)]
    public void ScreenshotClip_NeedsImageAndFileDescriptor(bool image, bool descriptor, bool expected) =>
        Assert.Equal(expected, ShotAlertGate.IsScreenshotClip(image, descriptor));

    [Fact]
    public void Texts()
    {
        Assert.Equal("Скриншот скопирован", ShotAlertGate.Text(ShotAlert.Copied).Title);
        var s = ShotAlertGate.Text(ShotAlert.Saved, @"C:\Users\x\Pictures\Screenshots\Screenshot (3).png");
        Assert.Equal("Скриншот сохранён", s.Title);
        Assert.Equal("Screenshot (3).png", s.Body); // только имя файла, без пути пользователя
    }

    [Fact]
    public void Setting_OnByDefault()
    {
        Assert.True(new AppSettings().ShowScreenshotAlerts);
        Assert.True(AppSettings.FromJson("{}").ShowScreenshotAlerts);
        Assert.False(AppSettings.FromJson("{\"ShowScreenshotAlerts\":false}").ShowScreenshotAlerts);
    }
}
