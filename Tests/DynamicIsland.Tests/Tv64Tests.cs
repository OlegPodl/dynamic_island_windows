using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using DynamicIsland.Core;
using DynamicIsland.Interop;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv64Tests
{
    [Theory]
    [InlineData(@"C:\Program Files\Zoom\bin\Zoom.exe", "Zoom")]
    [InlineData(@"C:\Users\me\AppData\Roaming\Telegram Desktop\Telegram.exe", "Telegram")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void AppName_FromExePath(string? path, string? expected) => Assert.Equal(expected, CaptureUse.AppName(path));

    [Fact]
    public void DisplayName_Description_ElseExe_NetworkNeverRead()
    {
        int reads = 0;
        string? Desc(string _) { reads++; return "Telegram Desktop"; }
        System.IO.DriveType Local(string _) => System.IO.DriveType.Fixed;
        System.IO.DriveType Net(string _) => System.IO.DriveType.Network;

        Assert.Equal("Telegram Desktop", CaptureUse.DisplayName(@"C:\T\Telegram.exe", Local, Desc));
        Assert.Equal("Telegram", CaptureUse.DisplayName(@"C:\T\Telegram.exe", Local, _ => new string('x', 41)));
        Assert.Equal("Telegram", CaptureUse.DisplayName(@"C:\T\Telegram.exe", Local, _ => throw new System.IO.IOException()));
        Assert.Equal("Telegram", CaptureUse.DisplayName(@"C:\T\Telegram.exe", Local, _ => "  "));
        reads = 0;
        Assert.Equal("Zoom", CaptureUse.DisplayName(@"\\srv\share\Zoom.exe", Local, Desc)); // UNC
        Assert.Equal("Zoom", CaptureUse.DisplayName(@"Z:\apps\Zoom.exe", Net, Desc));       // сетевой диск
        Assert.Equal(0, reads);
        Assert.Null(CaptureUse.DisplayName(null, Local, Desc));
    }

    [Fact]
    public void Tracker_ReportsOnlyChanges()
    {
        var t = new CaptureTracker();
        Assert.Equal(new[] { new CaptureChange(CaptureDevice.Microphone, "Telegram Desktop", true) },
            t.Update(CaptureDevice.Microphone, new[] { "Telegram Desktop" }));
        Assert.True(t.IsActive(CaptureDevice.Microphone));
        Assert.False(t.IsActive(CaptureDevice.Camera));
        Assert.Empty(t.Update(CaptureDevice.Microphone, new[] { "telegram desktop" })); // тот же, регистр не важен
        Assert.Equal(new[] { new CaptureChange(CaptureDevice.Microphone, "Telegram Desktop", false) },
            t.Update(CaptureDevice.Microphone, Array.Empty<string>()));
        Assert.False(t.IsActive(CaptureDevice.Microphone));
    }

    [Fact]
    public void Tracker_OffBeforeOn_AppsSorted_DevicesIndependent()
    {
        var t = new CaptureTracker();
        t.Update(CaptureDevice.Camera, new[] { "Zoom" });
        var c = t.Update(CaptureDevice.Camera, new[] { "Discord", "Teams" });
        Assert.Equal(new[]
        {
            new CaptureChange(CaptureDevice.Camera, "Zoom", false),
            new CaptureChange(CaptureDevice.Camera, "Discord", true),
            new CaptureChange(CaptureDevice.Camera, "Teams", true),
        }, c);
        Assert.Equal(new[] { "Discord", "Teams" }, t.Apps(CaptureDevice.Camera));
        Assert.Empty(t.Apps(CaptureDevice.Microphone));
    }

    // --- Сервис на подставных источниках ---

    private sealed class FakeSource : ICaptureSource
    {
        public FakeSource(CaptureDevice d, bool ok = true) { Device = d; _ok = ok; }
        private readonly bool _ok;
        public CaptureDevice Device { get; }
        public Action? Changed;
        public string[] Apps = Array.Empty<string>();
        public bool Disposed;
        public bool Start(Action changed) { Changed = changed; return _ok; }
        public IReadOnlyCollection<string> ActiveApps() => Apps;
        public void Dispose() => Disposed = true;
    }

    private static CaptureChange Next(BlockingCollection<CaptureChange> q)
    {
        Assert.True(q.TryTake(out var c, TimeSpan.FromSeconds(5)), "событие не пришло за 5 с");
        return c;
    }

    [Fact]
    public void Service_InitialState_ThenSourceEvents()
    {
        var cam = new FakeSource(CaptureDevice.Camera);
        var mic = new FakeSource(CaptureDevice.Microphone) { Apps = new[] { "Telegram Desktop" } };
        var q = new BlockingCollection<CaptureChange>();
        using var svc = new CaptureIndicatorService(a => a(), () => new ICaptureSource[] { cam, mic });
        svc.Changed += q.Add;

        svc.SetEnabled(true);
        Assert.Equal(new CaptureChange(CaptureDevice.Microphone, "Telegram Desktop", true), Next(q));

        cam.Apps = new[] { "Zoom" };
        cam.Changed!();
        Assert.Equal(new CaptureChange(CaptureDevice.Camera, "Zoom", true), Next(q));
        Assert.Equal(new[] { "Zoom" }, svc.Apps(CaptureDevice.Camera));

        cam.Apps = Array.Empty<string>();
        cam.Changed!();
        Assert.Equal(new CaptureChange(CaptureDevice.Camera, "Zoom", false), Next(q));
        Assert.True(svc.IsActive(CaptureDevice.Microphone));
    }

    [Fact]
    public void Service_Off_ClearsIndicator_DisposesSources_NoMoreEvents()
    {
        var mic = new FakeSource(CaptureDevice.Microphone) { Apps = new[] { "Discord" } };
        var q = new BlockingCollection<CaptureChange>();
        using var svc = new CaptureIndicatorService(a => a(), () => new ICaptureSource[] { mic });
        svc.Changed += q.Add;
        svc.SetEnabled(true);
        Assert.True(Next(q).Active);

        svc.SetEnabled(false);
        Assert.Equal(new CaptureChange(CaptureDevice.Microphone, "Discord", false), Next(q));
        Assert.True(mic.Disposed);
        mic.Apps = new[] { "Zoom" };
        mic.Changed!();
        Assert.False(q.TryTake(out _, TimeSpan.FromMilliseconds(500)));
    }

    [Fact]
    public void Service_FailedSource_Disposed_OthersWork()
    {
        var cam = new FakeSource(CaptureDevice.Camera, ok: false);
        var mic = new FakeSource(CaptureDevice.Microphone) { Apps = new[] { "Zoom" } };
        var q = new BlockingCollection<CaptureChange>();
        using var svc = new CaptureIndicatorService(a => a(), () => new ICaptureSource[] { cam, mic });
        svc.Changed += q.Add;
        svc.SetEnabled(true);
        Assert.Equal(CaptureDevice.Microphone, Next(q).Device);
        Assert.True(cam.Disposed);
    }

    [Fact]
    public void RealSources_StartAndStop_DoNotThrow()
    {
        // Настоящие WASAPI/MF: подписка и отписка без исключений, даже без устройств
        using var mic = new MicCaptureSource();
        using var cam = new CameraCaptureSource();
        mic.Start(() => { });
        cam.Start(() => { });
        Assert.NotNull(mic.ActiveApps());
        Assert.NotNull(cam.ActiveApps());
    }

    [Fact]
    public void Settings_DefaultOff() => Assert.False(new AppSettings().CaptureIndicatorEnabled);

    /// <summary>
    /// Живой замер (не в обычном прогоне): DI_LIVE_MIC=1 — дочерний PowerShell пишет с микрофона через MCI,
    /// индикатор должен увидеть его по событию WASAPI, а после выхода — погасить.
    /// </summary>
    [Fact]
    public void Live_Microphone_SeenAndCleared()
    {
        if (Environment.GetEnvironmentVariable("DI_LIVE_MIC") != "1") return;
        var q = new BlockingCollection<CaptureChange>();
        using var svc = new CaptureIndicatorService(a => a());
        svc.Changed += q.Add;
        svc.SetEnabled(true);
        System.Threading.Thread.Sleep(1000);
        while (q.TryTake(out _)) { }

        var ps = Process.Start(new ProcessStartInfo("powershell.exe",
            "-NoProfile -Command \"Add-Type -Namespace W -Name M -MemberDefinition '[DllImport(\\\"winmm.dll\\\",CharSet=CharSet.Unicode)] public static extern int mciSendString(string c, System.Text.StringBuilder r, int n, System.IntPtr h);'; " +
            "[W.M]::mciSendString('open new type waveaudio alias r', $null, 0, 0); [W.M]::mciSendString('record r', $null, 0, 0); Start-Sleep 3; [W.M]::mciSendString('close r', $null, 0, 0); Start-Sleep 6\"")
        { UseShellExecute = false, CreateNoWindow = true })!;
        var on = Next(q);
        Assert.Equal(CaptureDevice.Microphone, on.Device);
        Assert.True(on.Active);
        Assert.Contains("PowerShell", on.App, StringComparison.OrdinalIgnoreCase);
        // Запись закрыта, а процесс ещё жив 6 с: «выкл» должно прийти по смене состояния сессии, а не по выходу процесса
        var off = Next(q);
        Assert.False(off.Active);
        Assert.Equal(on.App, off.App);
        Assert.False(ps.HasExited);
        ps.WaitForExit(15000);
    }
}
