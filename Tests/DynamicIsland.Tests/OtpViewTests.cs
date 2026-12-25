using System.IO;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class OtpViewTests
{
    private static string Src(string rel, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", rel)));

    [Theory]
    [InlineData(4, "\u2022\u2022\u2022\u2022")]
    [InlineData(6, "\u2022\u2022\u2022\u2022\u2022\u2022")]
    [InlineData(8, "\u2022\u2022\u2022\u2022\u2022\u2022\u2022\u2022")]
    [InlineData(99, "\u2022\u2022\u2022\u2022\u2022\u2022\u2022\u2022")] // не длиннее максимума: длина не выдаёт лишнего
    [InlineData(-1, "")]
    public void Mask_ByLength(int len, string expected) => Assert.Equal(expected, OtpView.Mask(len));

    [Fact]
    public void OfferBody_HasMaskNoDigits()
    {
        var body = OtpView.OfferBody(6);
        Assert.DoesNotContain(body, char.IsDigit);
        Assert.Contains("скопировать", body);
    }

    [Theory]
    [InlineData("Telegram", "Код из «Telegram»")]
    [InlineData("  Банк ", "Код из «Банк»")]
    [InlineData("", "Код подтверждения")]
    [InlineData("   ", "Код подтверждения")]
    public void Title_ByApp(string app, string expected) => Assert.Equal(expected, OtpView.Title(app));

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]   // спит
    [InlineData(false, true, false)]   // пилюля раскрыта
    [InlineData(true, true, false)]
    public void CanShow_NotDormantNotExpanded(bool dormant, bool expanded, bool expected) => Assert.Equal(expected, OtpView.CanShow(dormant, expanded));

    [Fact]
    public void CopiedBody_NamesThirtySeconds() => Assert.Contains("30 с", OtpView.CopiedBody);

    [Fact]
    public void Wiring_ClickCopiesAndNeverPrintsCode()
    {
        var s = Src("UI/IslandWindow.Otp.cs");
        Assert.Contains("_otp.Copy(_hwnd)", s);
        Assert.DoesNotContain("offer.Code,", s);     // в ShowHudCore уходит только длина
        Assert.DoesNotContain("offer.Code)", s.Replace("offer.Code.Length", ""));
        Assert.Contains("_otpCopied = true; // Copy снимает предложение", s); // Withdrawn внутри Copy не закрывает показ «Скопировано»
        Assert.DoesNotContain("new DispatcherTimer", s);                     // своих таймеров нет: берётся таймер уведомления
        Assert.Contains("TryOtpClick() || TryHudClick()", Src("UI/IslandWindow.xaml.cs"));
        Assert.Contains("AttachOtp(Otp!)", Src("App.xaml.cs"));
    }
}
