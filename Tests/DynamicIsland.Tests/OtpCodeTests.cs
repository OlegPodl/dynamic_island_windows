using System;
using DynamicIsland.Core;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DynamicIsland.Tests;

public class OtpCodeTests
{
    [Theory]
    [InlineData("Your verification code is 482913", "482913")]
    [InlineData("Код подтверждения: 5731", "5731")]
    [InlineData("G-123456 is your Google verification code", "123456")]
    [InlineData("Your code: 482 913", "482913")]
    [InlineData("Security code 123-456. Do not share", "123456")]
    [InlineData("Ваш одноразовый пароль 90817264", "90817264")]
    [InlineData("Login code 2024", "2024")]
    public void Finds_Code(string text, string expected) => Assert.Equal(expected, OtpCode.Find("Bank", text));

    [Theory]
    [InlineData("See you in 2024, meeting at 12:30")]            // нет слова-признака
    [InlineData("Your code is ready, order #123456")]            // номер заказа
    [InlineData("Verification: pay $4821 now")]                  // сумма
    [InlineData("Confirm: call +79161234567")]                   // телефон
    [InlineData("Код: скидка 15% на заказ")]                     // нет кода
    [InlineData("Confirm your meeting on 12:3045")]              // время/слипшееся
    [InlineData("Login in 2025")]                                // год
    [InlineData("Your password was changed 123 min ago")]        // единица времени
    [InlineData("Your lucky number is 482913")]                  // нет слова-признака
    [InlineData("Call code +4821 now")]                          // «+» — телефон
    [InlineData("code 123")]                                     // короткое
    [InlineData("code 123456789")]                               // длинное
    public void Rejects_NonCode(string text) => Assert.Null(OtpCode.Find("Msg", text));

    [Fact] public void PrefersNumberNearestKeyword() => Assert.Equal("771122", OtpCode.Find("Order 99887766 shipped", "Your code is 771122"));
    [Fact] public void NullAndEmpty_AreNull() { Assert.Null(OtpCode.Find(null, null)); Assert.Null(OtpCode.Find("", "")); }
    [Fact] public void CodeInTitle_Works() => Assert.Equal("112233", OtpCode.Find("Code 112233", null));
    [Fact] public void InvisibleChars_AreStrippedBeforeSearch() => Assert.Equal("482913", OtpCode.Find("c\u200Bode", "482\u202E913 is your code"));
    [Fact] public void ToString_HidesCode() => Assert.DoesNotContain("482913", new OtpOffer("482913", "Bank", DateTime.UtcNow).ToString());
    [Fact] public void Lifetimes_AreShort() { Assert.Equal(TimeSpan.FromSeconds(30), OtpCode.ClipboardLifetime); Assert.True(OtpCode.OfferLifetime <= TimeSpan.FromMinutes(1)); }
    [Fact] public void HugeText_IsBoundedAndFast()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        OtpCode.Find(new string('9', 100000), "code " + new string('1', 100000));
        Assert.True(sw.ElapsedMilliseconds < 500);
    }

    private static string Src(string rel, [CallerFilePath] string here = "") => File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", rel)));

    [Fact] public void Copy_UsesSecretWrite_WithHistoryExcludeMarks()
    {
        var svc = Src("Services/OtpService.cs");
        Assert.Contains("WriteSecretText", svc);
        Assert.DoesNotContain("ClipboardNative.WriteText(", svc);
        var native = Src("Interop/ClipboardNative.cs");
        var secret = native[native.IndexOf("public static bool WriteSecretText", StringComparison.Ordinal)..];
        Assert.Contains("ExcludeClipboardContentFromMonitorProcessing", secret);
        Assert.Contains("CanIncludeInClipboardHistory", secret);
    }

    [Fact] public void Code_NeverGoesToLog()
    {
        foreach (var line in Src("Services/OtpService.cs").Split('\n'))
            if (line.Contains("Log.Write")) Assert.DoesNotContain(".Code", line);
    }

    [Fact] public void Consider_RunsOnlyAfterMuteAndQuietChecks()
    {
        var n = Src("Services/NotificationService.cs");
        int quiet = n.IndexOf("quiet app", StringComparison.Ordinal), muted = n.IndexOf("muted app", StringComparison.Ordinal);
        int otp = n.IndexOf("Otp?.Consider", StringComparison.Ordinal);
        Assert.True(quiet > 0 && muted > 0 && otp > quiet && otp > muted);
    }

    [Fact] public void ClipboardIsCleared_OnlyIfUnchanged_AndOnDispose()
    {
        var svc = Src("Services/OtpService.cs");
        Assert.Contains("ClearIfText", svc);
        Assert.Contains("if (_copied != null) ClearClipboard()", svc);
    }

    [Fact] public void ClearIfText_FallsBackToOwnerlessOpen_WhenWindowIsGone()
    {
        var native = Src("Interop/ClipboardNative.cs");
        var clear = native[native.IndexOf("public static bool ClearIfText", StringComparison.Ordinal)..];
        clear = clear[..clear.IndexOf("private static int? ReadDword", StringComparison.Ordinal)];
        Assert.Contains("OpenWithRetry(hwnd) && !OpenWithRetry(IntPtr.Zero)", clear);
    }

    [Fact] public void Regex_IsNotCompiled_ForMinimalStartupFootprint() => Assert.DoesNotContain("RegexOptions.Compiled", Src("Core/OtpCode.cs"));
}
