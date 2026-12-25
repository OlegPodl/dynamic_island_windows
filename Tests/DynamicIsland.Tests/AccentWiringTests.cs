using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>Акцент активных элементов хаба идёт из одного места: обложка играет — её цвет, иначе цвет темы.</summary>
public class AccentWiringTests
{
    private static string Src(string rel, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", rel)));

    [Fact]
    public void BothCoverBranches_GoThroughSetAccent()
    {
        var s = Src("UI/IslandWindow.xaml.cs");
        Assert.Contains("SetAccent(hi);", s);
        Assert.Contains("SetAccent(_themeAccent);", s);
        Assert.Contains("SetAccent(_coverAccentBrush ?? _themeAccent);", s); // смена темы при играющей обложке не сбивает акцент
    }

    [Fact]
    public void SetAccent_PaintsVolumeBarsAndProgress()
    {
        var s = Src("UI/IslandWindow.xaml.cs");
        Assert.Contains("_hubVolume?.SetAccent(accent);", s);
        Assert.Contains("_playerVolume?.SetAccent(accent);", s);
        Assert.Contains("MediaProgressFill.Background = accent;", s);
        Assert.Contains("Fill=\"{DynamicResource IslandAccent}\"", Src("UI/IslandWindow.xaml"));
    }
}
