using System;
using System.Collections.Concurrent;
using System.Linq;
using DynamicIsland.Core;
using DynamicIsland.Services;
using Microsoft.Win32;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv64Tests
{
    [Theory]
    [InlineData(5, 0, true)]
    [InlineData(5, 7, false)]
    [InlineData(0, 0, false)] // запись есть, но устройство не открывали
    public void InUse_StartWithoutStop(long start, long stop, bool expected) =>
        Assert.Equal(expected, CaptureUse.InUse(start, stop));

    [Theory]
    [InlineData("C:#Program Files#Zoom#bin#Zoom.exe", true, "Zoom")]
    [InlineData("C:#Users#me#AppData#Local#Discord#app-1.0#Discord.exe", true, "Discord")]
    [InlineData("Microsoft.WindowsCamera_8wekyb3d8bbwe", false, "WindowsCamera")]
    [InlineData("MSTeams_8wekyb3d8bbwe", false, "MSTeams")]
    [InlineData("", false, "?")]
    public void AppName_Readable(string key, bool nonPackaged, string expected) =>
        Assert.Equal(expected, CaptureUse.AppName(key, nonPackaged));

    [Fact]
    public void Tracker_ReportsOnlyChanges()
    {
        var t = new CaptureTracker();
        var zoomOn = new CaptureEntry("C:#Zoom.exe", true, 10, 0);
        var c = t.Update(CaptureDevice.Camera, new[] { zoomOn, new CaptureEntry("Old_x", false, 1, 2) });
        Assert.Equal(new[] { new CaptureChange(CaptureDevice.Camera, "Zoom", true) }, c);
        Assert.True(t.IsActive(CaptureDevice.Camera));
        Assert.False(t.IsActive(CaptureDevice.Microphone));

        Assert.Empty(t.Update(CaptureDevice.Camera, new[] { zoomOn })); // повтор того же — тишина

        c = t.Update(CaptureDevice.Camera, new[] { zoomOn with { Stop = 20 } });
        Assert.Equal(new[] { new CaptureChange(CaptureDevice.Camera, "Zoom", false) }, c);
        Assert.False(t.IsActive(CaptureDevice.Camera));
    }

    [Fact]
    public void Tracker_DevicesIndependent_AppsSorted()
    {
        var t = new CaptureTracker();
        t.Update(CaptureDevice.Microphone, new[]
        {
            new CaptureEntry("C:#b#Zoom.exe", true, 1, 0),
            new CaptureEntry("C:#a#Discord.exe", true, 1, 0),
        });
        Assert.Equal(new[] { "Discord", "Zoom" }, t.Apps(CaptureDevice.Microphone));
        Assert.Empty(t.Apps(CaptureDevice.Camera));
        Assert.Empty(t.Update(CaptureDevice.Camera, Array.Empty<CaptureEntry>()));
        Assert.Equal(2, t.Apps(CaptureDevice.Microphone).Count);
    }

    // --- Реестр: своя временная ветка в HKCU, живой ConsentStore не трогаем ---

    private sealed class TempStore : IDisposable
    {
        public readonly string Root = @"Software\DynamicIslandTests\tv64-" + Guid.NewGuid().ToString("N");
        public TempStore()
        {
            Registry.CurrentUser.CreateSubKey(Root + @"\webcam\NonPackaged")!.Dispose();
            Registry.CurrentUser.CreateSubKey(Root + @"\microphone")!.Dispose();
        }
        public void Set(string sub, long start, long stop)
        {
            using var k = Registry.CurrentUser.CreateSubKey(Root + "\\" + sub)!;
            k.SetValue("LastUsedTimeStart", start, RegistryValueKind.QWord);
            k.SetValue("LastUsedTimeStop", stop, RegistryValueKind.QWord);
        }
        public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(Root, false);
    }

    [Fact]
    public void ReadEntries_PackagedAndNonPackaged()
    {
        using var s = new TempStore();
        s.Set(@"webcam\Microsoft.WindowsCamera_8wekyb3d8bbwe", 5, 0);
        s.Set(@"webcam\NonPackaged\C:#Zoom#Zoom.exe", 7, 9);
        using var cam = Registry.CurrentUser.OpenSubKey(s.Root + @"\webcam")!;
        var list = CaptureIndicatorService.ReadEntries(cam).OrderBy(e => e.Key).ToList();
        Assert.Equal(new[]
        {
            new CaptureEntry("C:#Zoom#Zoom.exe", true, 7, 9),
            new CaptureEntry("Microsoft.WindowsCamera_8wekyb3d8bbwe", false, 5, 0),
        }, list);
    }

    private static CaptureChange Next(BlockingCollection<CaptureChange> q)
    {
        Assert.True(q.TryTake(out var c, TimeSpan.FromSeconds(5)), "событие не пришло за 5 с");
        return c;
    }

    [Fact]
    public void Service_ReportsInitialState_ThenRegistryChanges()
    {
        using var s = new TempStore();
        s.Set(@"microphone\NonPackaged\C:#Discord.exe", 3, 0); // уже говорит до старта
        var q = new BlockingCollection<CaptureChange>();
        using var svc = new CaptureIndicatorService(a => a(), s.Root);
        svc.Changed += q.Add;

        svc.SetEnabled(true);
        Assert.Equal(new CaptureChange(CaptureDevice.Microphone, "Discord", true), Next(q));
        Assert.True(svc.IsActive(CaptureDevice.Microphone));

        s.Set(@"webcam\NonPackaged\C:#Zoom#Zoom.exe", 10, 0); // камера включилась — без опроса, по уведомлению реестра
        Assert.Equal(new CaptureChange(CaptureDevice.Camera, "Zoom", true), Next(q));
        Assert.Equal(new[] { "Zoom" }, svc.Apps(CaptureDevice.Camera));

        s.Set(@"webcam\NonPackaged\C:#Zoom#Zoom.exe", 10, 11); // выключилась
        Assert.Equal(new CaptureChange(CaptureDevice.Camera, "Zoom", false), Next(q));
        Assert.False(svc.IsActive(CaptureDevice.Camera));
    }

    [Fact]
    public void Service_Disabled_NoEvents_AndOffClearsIndicator()
    {
        using var s = new TempStore();
        s.Set(@"microphone\Some.App_hash", 3, 0);
        var q = new BlockingCollection<CaptureChange>();
        using var svc = new CaptureIndicatorService(a => a(), s.Root);
        svc.Changed += q.Add;

        svc.SetEnabled(true);
        Assert.True(Next(q).Active);
        svc.SetEnabled(false);
        Assert.Equal(new CaptureChange(CaptureDevice.Microphone, "App", false), Next(q)); // погасили при выключении
        s.Set(@"webcam\NonPackaged\C:#Zoom.exe", 10, 0);
        Assert.False(q.TryTake(out _, TimeSpan.FromMilliseconds(700))); // подписок нет — тишина
    }

    [Fact]
    public void Service_MissingStore_DoesNotThrow()
    {
        using var svc = new CaptureIndicatorService(a => a(), @"Software\DynamicIslandTests\nope-" + Guid.NewGuid().ToString("N"));
        svc.SetEnabled(true);
        Assert.False(svc.IsActive(CaptureDevice.Camera));
    }

    [Fact]
    public void Settings_DefaultOff() => Assert.False(new AppSettings().CaptureIndicatorEnabled);
}
