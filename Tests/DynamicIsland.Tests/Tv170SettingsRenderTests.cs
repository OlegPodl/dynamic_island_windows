using System.IO;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv170SettingsRenderTests
{
    private static string Src(string name)
    {
        var d = new DirectoryInfo(System.AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "DynamicIsland.csproj"))) d = d.Parent;
        return File.ReadAllText(Path.Combine(d!.FullName, "UI", name));
    }

    [Fact]
    public void SettingsWindow_RendersInSoftware_BodyWasWhiteOnGpu()
    {
        var s = Src("SettingsWindow.xaml.cs");
        Assert.Contains("ct.RenderMode = RenderMode.SoftwareOnly;", s);
        Assert.Contains("using System.Windows.Interop;", s);
    }
}
