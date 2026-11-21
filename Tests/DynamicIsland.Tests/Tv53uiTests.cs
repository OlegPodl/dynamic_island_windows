using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-53ui: ползунок громкости приложения в хабе и на экране плеера.</summary>
public class Tv53uiTests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
    private static string Src(params string[] p) => File.ReadAllText(Path.Combine(p.Prepend(Root()).ToArray()));

    [Fact]
    public void Volume_HasNoTimers_NoPolling()
    {
        foreach (var f in new[] { "IslandWindow.Volume.cs", "VolumeBar.cs" })
        {
            var s = Src("UI", f);
            Assert.DoesNotContain("DispatcherTimer", s);
            Assert.DoesNotContain("Task.Delay", s);
            Assert.DoesNotContain("BeginAnimation", s);
        }
    }

    [Fact]
    public void Volume_AttachedOnlyWhileHubPlayerOrPlayerScreenVisible_AndDetachedOnClose()
    {
        var v = Src("UI", "IslandWindow.Volume.cs");
        int a = v.IndexOf("private bool WantVolume", StringComparison.Ordinal);
        var want = v.Substring(a, 400);
        Assert.Contains("!Dormant", want);
        Assert.Contains("_currentLayer == HubLayer", want);
        Assert.Contains("_currentLayer == MediaLayer", want);
        Assert.Contains("DetachVolume();", Src("UI", "IslandWindow.xaml.cs"));          // при закрытии окна
        Assert.Contains("UpdateVolumeAttach();", Src("UI", "IslandWindow.xaml.cs"));    // при смене вида
    }

    [Fact]
    public void Volume_ChangedEventGoesThroughDispatcher_AndBarsHiddenWithoutSession()
    {
        var v = Src("UI", "IslandWindow.Volume.cs");
        Assert.Contains("Dispatcher.BeginInvoke", v.Substring(v.IndexOf("private void OnAppVolumeChanged", StringComparison.Ordinal), 200));
        Assert.Contains("if (!ok) SetVolumeBarsVisible(false);", v);
        Assert.Contains("Visibility = Visibility.Collapsed", v); // стартуют скрытыми
    }

    [Fact]
    public void Slider_MouseUpIsHandled_SoClickDoesNotOpenPlayer_AndExternalUpdatesDontFightDrag()
    {
        var b = Src("UI", "VolumeBar.cs");
        Assert.Contains("e.Handled = true; // клик по ползунку", b);
        Assert.Contains("if (_dragging) return;", b); // SetState во время перетаскивания
        Assert.Contains("Math.Clamp(", b);
    }
}
