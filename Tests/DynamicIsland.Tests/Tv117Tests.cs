using System.Linq;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv117Tests
{
    private static System.IO.DriveType Local(string _) => System.IO.DriveType.Fixed;

    [Fact]
    public void Description_ControlAndBidi_AreStripped()
    {
        var n = CaptureUse.DisplayName(@"C:\a\a.exe", Local, _ => "Team\u202Es\r\nX");
        Assert.DoesNotContain('\u202E', n!);
        Assert.DoesNotContain('\n', n!);
        Assert.DoesNotContain('\r', n!);
    }

    [Fact]
    public void SameName_DifferentPath_NotMerged()
    {
        var t = new CaptureTracker();
        var real = CaptureUse.Key("Microsoft Teams", @"C:\Program Files\Teams\teams.exe");
        var fake = CaptureUse.Key("Microsoft Teams", @"C:\Users\x\fake.exe");
        t.Update(CaptureDevice.Camera, new[] { real });
        var ch = t.Update(CaptureDevice.Camera, new[] { real, fake });
        Assert.Single(ch);                       // фальшивка — отдельное включение
        Assert.Equal("Microsoft Teams", ch[0].App);
        Assert.Equal(2, t.Apps(CaptureDevice.Camera).Count);
    }

    [Fact]
    public void SamePath_Merged_ShownWithoutPath()
    {
        var t = new CaptureTracker();
        var k = CaptureUse.Key("Zoom", @"C:\z\Zoom.exe");
        t.Update(CaptureDevice.Microphone, new[] { k, k });
        Assert.Equal(new[] { "Zoom" }, t.Apps(CaptureDevice.Microphone).ToArray());
    }
}
