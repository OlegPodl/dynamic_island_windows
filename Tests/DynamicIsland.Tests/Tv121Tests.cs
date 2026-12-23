using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv121Tests
{
    [Fact]
    public void DownloadText_StripsBidiAndControl()
    {
        var body = DownloadGate.Text("C:\\d\\photo\u202Egpj.exe\r\n").Body;
        Assert.Equal("photogpj.exe", body);
    }

    [Fact]
    public void ScreenshotText_StripsBidiAndControl()
    {
        var body = ShotAlertGate.Text(ShotAlert.Saved, "C:\\d\\a\u202E\u200Bgnp.exe\n").Body;
        Assert.Equal("agnp.exe", body);
    }
}
