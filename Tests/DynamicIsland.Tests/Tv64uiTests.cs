using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-64ui: точки камеры/микрофона в пилюле, имена приложений в хабе, галочка в настройках.</summary>
public class Tv64uiTests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
    private static string Src(params string[] p) => File.ReadAllText(Path.Combine(p.Prepend(Root()).ToArray()));

    [Fact]
    public void Line_NamesDeviceAndApps_NullWhenNobody()
    {
        Assert.Equal("Камера: Zoom, Teams", CaptureView.Line(CaptureDevice.Camera, new[] { "Zoom", "Teams" }));
        Assert.Equal("Микрофон: Discord", CaptureView.Line(CaptureDevice.Microphone, new[] { "Discord" }));
        Assert.Null(CaptureView.Line(CaptureDevice.Camera, Array.Empty<string>()));
    }

    [Fact]
    public void Colors_DifferPerDevice_AndXamlUsesThem()
    {
        Assert.NotEqual(CaptureView.Color(CaptureDevice.Camera), CaptureView.Color(CaptureDevice.Microphone));
        var x = Src("UI", "IslandWindow.xaml");
        foreach (var (name, dev) in new[] { ("CaptureCamDot", CaptureDevice.Camera), ("CaptureCamDotMedia", CaptureDevice.Camera),
                                            ("CaptureMicDot", CaptureDevice.Microphone), ("CaptureMicDotMedia", CaptureDevice.Microphone) })
        {
            int i = x.IndexOf($"x:Name=\"{name}\"", StringComparison.Ordinal);
            Assert.True(i > 0, name);
            var tag = x.Substring(i, x.IndexOf("/>", i, StringComparison.Ordinal) - i);
            Assert.Contains($"Fill=\"{CaptureView.Color(dev)}\"", tag);
            Assert.Contains("Visibility=\"Collapsed\"", tag); // по умолчанию не горит
        }
    }

    [Fact]
    public void Dots_InBothCompactLayers()
    {
        var x = Src("UI", "IslandWindow.xaml");
        int compact = x.IndexOf("x:Name=\"CompactLayer\"", StringComparison.Ordinal);
        int media = x.IndexOf("x:Name=\"CompactMediaLayer\"", StringComparison.Ordinal);
        int hub = x.IndexOf("x:Name=\"HubLayer\"", StringComparison.Ordinal);
        int cam = x.IndexOf("x:Name=\"CaptureCamDot\"", StringComparison.Ordinal);
        int camMedia = x.IndexOf("x:Name=\"CaptureCamDotMedia\"", StringComparison.Ordinal);
        Assert.True(compact < cam && cam < media);
        Assert.True(media < camMedia && camMedia < hub);
        Assert.True(x.IndexOf("x:Name=\"HubCaptureCam\"", StringComparison.Ordinal) > hub);
    }

    [Fact]
    public void Update_SetsAllFourDots_AndHubLines_FromService()
    {
        var u = Src("UI", "IslandWindow.Capture.cs");
        foreach (var n in new[] { "CaptureCamDot.Visibility = camV", "CaptureCamDotMedia.Visibility = camV",
                                  "CaptureMicDot.Visibility = micV", "CaptureMicDotMedia.Visibility = micV" })
            Assert.Contains(n, u);
        Assert.Contains("c.Apps(CaptureDevice.Camera)", u);
        Assert.Contains("c.Apps(CaptureDevice.Microphone)", u);
        Assert.Contains("capture.Changed += OnCaptureChanged;", u);
        Assert.Contains("_capture.Changed -= OnCaptureChanged;", u);
        Assert.DoesNotContain("Timer", u);
        foreach (var line in u.Split('\n').Where(l => l.Contains("Log.Write")))
            Assert.DoesNotContain("Apps", line); // имена приложений в журнал не пишем
    }

    [Fact]
    public void App_CreatesAttachesEnablesDisposes()
    {
        var a = Src("App.xaml.cs");
        int create = a.IndexOf("_capture = new CaptureIndicatorService(a => Dispatcher.BeginInvoke(a));", StringComparison.Ordinal);
        int attach = a.IndexOf("_island.AttachCapture(_capture);", StringComparison.Ordinal);
        int enable = a.IndexOf("_capture.SetEnabled(Settings.CaptureIndicatorEnabled);", StringComparison.Ordinal);
        Assert.True(create > 0 && attach > create && enable > attach, "подписка до первого скана");
        Assert.Contains("_capture?.Dispose();", a);
        Assert.Contains("DetachCapture();", Src("UI", "IslandWindow.xaml.cs"));
    }

    [Fact]
    public void Settings_ToggleSavesAndAppliesLive()
    {
        var x = Src("UI", "SettingsWindow.xaml");
        Assert.Contains("x:Name=\"CaptureBox\"", x);
        Assert.Contains("Checked=\"Capture_Changed\" Unchecked=\"Capture_Changed\"", x);
        var c = Src("UI", "SettingsWindow.xaml.cs");
        Assert.Contains("CaptureBox.IsChecked = settings.CaptureIndicatorEnabled;", c);
        Assert.Contains("_settings.CaptureIndicatorEnabled = CaptureBox.IsChecked == true;", c);
        Assert.Contains("((App)Application.Current).Capture?.SetEnabled(_settings.CaptureIndicatorEnabled)", c);
    }
}
