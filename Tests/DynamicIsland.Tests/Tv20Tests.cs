using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class ProtocolLaunchPolicyTests
{
    [Theory]
    [InlineData(@"C:\Windows\System32\calc.exe")]
    [InlineData(@"C:/Users/x/Downloads/run.bat")]
    [InlineData(@"c:\x\evil.lnk")]
    [InlineData(@"C:\x\app.hta")]
    [InlineData(@"\\attacker\share\payload.exe")]
    [InlineData("//attacker/share/payload.exe")]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("file://attacker/share/x.exe")]
    [InlineData("FILE:///C:/x.bat")]
    [InlineData(@"..\..\x.exe")]
    [InlineData("calc.exe")]
    [InlineData("payload.bat")]
    [InlineData("shell:startup")]
    [InlineData("search-ms:query=x&crumb=location:\\\\attacker\\share")]
    [InlineData("ms-msdt:/id PCWDiagnostic /skip force")]
    [InlineData("ms-officecmd:{}")]
    [InlineData("ms-appinstaller:?source=https://x/y.msix")]
    [InlineData("javascript:alert(1)")]
    [InlineData("vbscript:msgbox(1)")]
    [InlineData("  ")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("https://ok.example/\u0000x")]
    public void Dangerous_IsRefused(string? launch)
    {
        Assert.False(ProtocolLaunchPolicy.TryGetSafeUri(launch, out var uri, out var reason));
        Assert.Null(uri);
        Assert.NotEqual("", reason);
    }

    [Theory]
    [InlineData("ms-settings:notifications")]
    [InlineData("https://example.com/path?q=1")]
    [InlineData("http://example.com/")]
    [InlineData("tg://resolve?domain=x")]
    [InlineData("spotify:track:123")]
    [InlineData("mailto:a@example.com")]
    public void LinkUris_AreAllowed(string launch)
    {
        Assert.True(ProtocolLaunchPolicy.TryGetSafeUri(launch, out var uri, out _));
        Assert.NotNull(uri);
        Assert.False(uri!.IsFile);
    }

    [Theory]
    [InlineData(@"C:\Windows\System32\calc.exe")]
    [InlineData(@"\\attacker\share\x.exe")]
    [InlineData("file:///C:/x.bat")]
    [InlineData("ms-msdt:/id x")]
    public void Decide_ProtocolWithDangerousLaunch_IsRefused(string launch)
    {
        var payload = $"<toast activationType=\"Protocol\" launch=\"{System.Security.SecurityElement.Escape(launch)}\"><visual/></toast>";
        var d = ProtocolLaunchPolicy.Decide(payload);
        Assert.Equal(ActivationKind.Refuse, d.Kind);
        Assert.Null(d.Uri);
    }

    [Fact]
    public void Decide_ProtocolLink_IsProtocol_ForegroundArgs_AreCom()
    {
        var link = ProtocolLaunchPolicy.Decide("<toast activationType=\"protocol\" launch=\"tg://resolve?domain=x\"/>");
        Assert.Equal(ActivationKind.Protocol, link.Kind);
        Assert.Equal("tg", link.Uri!.Scheme);

        // Без protocol launch — аргументы для COM-активатора приложения, а не путь для запуска
        var com = ProtocolLaunchPolicy.Decide("<toast launch=\"C:\\x\\evil.exe\"/>");
        Assert.Equal(ActivationKind.Com, com.Kind);
        Assert.Null(com.Uri);

        Assert.Equal(ActivationKind.Refuse, ProtocolLaunchPolicy.Decide("<toast/>").Kind);
        Assert.Equal(ActivationKind.Refuse, ProtocolLaunchPolicy.Decide("not xml").Kind);
    }

    [Fact]
    public void TooLong_IsRefused()
    {
        Assert.False(ProtocolLaunchPolicy.TryGetSafeUri("https://x/" + new string('a', ProtocolLaunchPolicy.MaxLength), out _, out _));
    }

    [Fact]
    public void Fallback_NoTitle_TakesNothing()
    {
        // Прежнее поведение — «последнее уведомление приложения» с чужим launch
        var recent = new[] { "<toast launch=\"other\"><visual>Другое</visual></toast>" };
        Assert.Null(ProtocolLaunchPolicy.PickByTitle(recent, null));
        Assert.Null(ProtocolLaunchPolicy.PickByTitle(recent, ""));
    }

    [Fact]
    public void Fallback_TitleNotFound_TakesNothing()
    {
        var recent = new[] { "<toast launch=\"other\"><text>Другое</text></toast>" };
        Assert.Null(ProtocolLaunchPolicy.PickByTitle(recent, "Иван"));
    }

    [Fact]
    public void Fallback_UniqueTitle_IsTaken_AmbiguousIsNot()
    {
        var a = "<toast launch=\"a\"><text>Иван &amp; Ко</text></toast>";
        var b = "<toast launch=\"b\"><text>Пётр</text></toast>";
        Assert.Equal(a, ProtocolLaunchPolicy.PickByTitle(new[] { b, a }, "Иван & Ко"));

        var a2 = "<toast launch=\"a2\"><text>Иван &amp; Ко</text></toast>";
        Assert.Null(ProtocolLaunchPolicy.PickByTitle(new[] { a, b, a2 }, "Иван & Ко"));
    }
}
