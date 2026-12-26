using System.IO;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv148uiTests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Src(string dir, string file) =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", dir, file))).Replace("\r\n", "\n");

    [Theory]
    [InlineData(HelperStatus.Running, "Работает", true, "Отключить", false)]
    [InlineData(HelperStatus.InstalledNotRunning, "Установлен, не запущен", false, "Отключить", true)]
    [InlineData(HelperStatus.NotInstalled, "Не установлен", false, "Включить", true)]
    public void Status_TextsAndFlags(HelperStatus s, string text, bool active, string button, bool uipi)
    {
        Assert.Equal(text, KeyHelperUiRules.StatusText(s));
        Assert.Equal(active, KeyHelperUiRules.IsActive(s));
        Assert.Equal(button, KeyHelperUiRules.ButtonText(s));
        Assert.Equal(uipi, KeyHelperUiRules.ShowUipiNote(s));
    }

    [Fact]
    public void Result_OkIsSilent_EveryFailureHasText()
    {
        Assert.Equal("", KeyHelperUiRules.ResultMessage(SetupResult.Ok, true));
        foreach (var r in new[] { SetupResult.Cancelled, SetupResult.NoHelperFile, SetupResult.DifferentAccount, SetupResult.Failed })
            Assert.NotEqual("", KeyHelperUiRules.ResultMessage(r, true));
        Assert.Contains("включить", KeyHelperUiRules.ResultMessage(SetupResult.Failed, true));
        Assert.Contains("отключить", KeyHelperUiRules.ResultMessage(SetupResult.Failed, false));
    }

    [Fact]
    public void Hint_IsBackendTrustNoteVerbatim()
    {
        Assert.Equal(KeyHelperSetupRules.TrustNote, KeyHelperUiRules.Hint);
        Assert.Contains("UAC", KeyHelperUiRules.Hint);
        Assert.Contains("антивирус", KeyHelperUiRules.Hint);
    }

    [Fact]
    public void Window_WiresButtonToSetupAndAttachesHelperOnOk()
    {
        var cs = Src("UI", "SettingsWindow.xaml.cs");
        Assert.Contains("KeyHelperSetup.InstallAsync()", cs);
        Assert.Contains("KeyHelperSetup.UninstallAsync()", cs);
        Assert.Contains("r == SetupResult.Ok) ((App)Application.Current).Intercept?.AttachHelperNow()", cs);
        Assert.Contains("_helperBusy", cs);                       // повторный клик во время UAC не запускает второй раз
        Assert.Contains("Activated += (_, _) => RefreshHelper()", cs); // статус обновляется при возврате в окно
        var xaml = Src("UI", "SettingsWindow.xaml");
        Assert.Contains("Click=\"Helper_Click\"", xaml);
        Assert.Contains("x:Name=\"HelperStatusText\"", xaml);
    }
}
