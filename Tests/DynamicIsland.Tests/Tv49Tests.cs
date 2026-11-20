using System;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv49Tests
{
    private static readonly DateTime T0 = new(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData("a.crdownload", true)]
    [InlineData("a.zip.part", true)]
    [InlineData("a.tmp", true)]
    [InlineData("a.opdownload", true)]
    [InlineData("A.CRDOWNLOAD", true)]
    [InlineData("~x.zip", true)]
    [InlineData(".hidden", true)]
    [InlineData("desktop.ini", true)]
    [InlineData("", true)]
    [InlineData(null, true)]
    [InlineData("setup.exe", false)]
    [InlineData("report.pdf", false)]
    [InlineData("archive.zip", false)]
    public void IsTemp(string? name, bool expected) => Assert.Equal(expected, DownloadGate.IsTemp(name));

    [Theory]
    [InlineData("a.zip.crdownload", "a.zip", true)]
    [InlineData("Unconfirmed 1.crdownload", "setup.exe", true)]
    [InlineData("a.zip", "b.zip", false)]               // обычное переименование — не загрузка
    [InlineData("a.zip", "a.zip.part", false)]
    [InlineData("a.crdownload", "b.tmp", false)]
    public void CompletionRename(string o, string n, bool expected) => Assert.Equal(expected, DownloadGate.IsCompletionRename(o, n));

    [Theory]
    [InlineData(100, 100, true)]
    [InlineData(100, 250, false)]  // ещё растёт
    [InlineData(0, 0, false)]      // пустой файл — не загрузка
    [InlineData(-1, -1, false)]
    public void Settled(long before, long now, bool expected) => Assert.Equal(expected, DownloadGate.IsSettled(before, now));

    [Fact]
    public void SameName_Deduped_OtherNamePasses_LaterPasses()
    {
        var g = new DownloadGate();
        Assert.True(g.Accept("a.zip", T0));
        Assert.False(g.Accept("A.ZIP", T0.AddSeconds(5)));   // регистр не важен
        Assert.True(g.Accept("b.zip", T0.AddSeconds(5)));
        Assert.True(g.Accept("a.zip", T0.AddSeconds(16)));
    }

    [Fact]
    public void Memory_IsBounded()
    {
        var g = new DownloadGate();
        for (int i = 0; i < 500; i++) Assert.True(g.Accept("f" + i, T0.AddMilliseconds(i)));
        Assert.True(g.Accept("f499x", T0.AddSeconds(1)));
        Assert.True(g.Tracked <= 64);
    }

    [Fact]
    public void Text_OnlyFileName()
    {
        var t = DownloadGate.Text(@"C:\Users\x\Downloads\setup.exe");
        Assert.Equal("Загрузка завершена", t.Title);
        Assert.Equal("setup.exe", t.Body);
    }

    [Fact]
    public void Setting_OnByDefault()
    {
        Assert.True(new AppSettings().ShowDownloadAlerts);
        Assert.True(AppSettings.FromJson("{}").ShowDownloadAlerts);
        Assert.False(AppSettings.FromJson("{\"ShowDownloadAlerts\":false}").ShowDownloadAlerts);
    }
}
