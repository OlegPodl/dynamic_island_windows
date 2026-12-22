using System.Linq;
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

public class AppsFolderArgumentTests
{
    [Theory]
    [InlineData("Microsoft.WindowsCalculator_8wekyb3d8bbwe!App")]
    [InlineData("Telegram.TelegramDesktop")]
    [InlineData(@"{6D809377-6AF0-444B-8957-A3773F02200E}\Notepad++\notepad++.exe")]
    public void PlainAumid_IsQuoted(string appId)
    {
        Assert.Equal("\"shell:AppsFolder\\" + appId + "\"", AppLauncher.AppsFolderArgument(appId));
    }

    [Theory]
    [InlineData(@"App /root,C:\Windows")]
    [InlineData("App\" /e,\"C:\\")]
    [InlineData("App\tx")]
    [InlineData("App\u202Ex")]
    [InlineData("App'x")]
    [InlineData("")]
    [InlineData("   ")]
    public void AumidWithSeparators_IsRefused(string appId)
    {
        Assert.Null(AppLauncher.AppsFolderArgument(appId));
    }
}

public class GuessProcessNamesTests
{
    [Fact]
    public void GenericParts_AreNotGuessed()
    {
        var names = AppLauncher.GuessProcessNames("Microsoft.Windows.Photos_8wekyb3d8bbwe!App").ToArray();
        Assert.DoesNotContain("Microsoft", names, System.StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("Windows", names, System.StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("App", names, System.StringComparer.OrdinalIgnoreCase);
        Assert.Contains("Photos", names);
    }

    [Fact]
    public void DistinctiveNames_AreKept()
    {
        Assert.Contains("Telegram", AppLauncher.GuessProcessNames("Telegram.TelegramDesktop").ToArray());
        Assert.Equal("Spotify", AppLauncher.GuessProcessNames("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify").First());
        Assert.DoesNotContain("12345", AppLauncher.GuessProcessNames("Vendor.12345.Tool").ToArray());
    }
}

public class CoverLimitTests
{
    [Fact]
    public async System.Threading.Tasks.Task OverLimit_IsNull_AtLimit_IsRead()
    {
        Assert.Null(await DynamicIsland.Core.LimitedRead.ReadAsync(new System.IO.MemoryStream(new byte[MediaService.MaxCoverBytes + 1]), MediaService.MaxCoverBytes));
        var ok = await DynamicIsland.Core.LimitedRead.ReadAsync(new System.IO.MemoryStream(new byte[MediaService.MaxCoverBytes]), MediaService.MaxCoverBytes);
        Assert.Equal(MediaService.MaxCoverBytes, ok!.Length);
        Assert.Equal(5 * 1024 * 1024, MediaService.MaxCoverBytes);
    }
}

public class TrackTextTests
{
    [Fact]
    public void TrackText_IsCleaned()
    {
        Assert.Equal("Tele gram", MediaService.CleanTrackText("Tele\u202Egram"));
        Assert.Equal("a b", MediaService.CleanTrackText("a\u2028b"));
        Assert.Equal(LocalApiMessages.MaxTitleLength, MediaService.CleanTrackText(new string('x', 10_000)).Length);
        Assert.Equal("", MediaService.CleanTrackText(null));
    }
}

public class NativeSearchPathTests
{
    [Fact]
    public void Assembly_LoadsNativeLibrariesOnlyFromSystem32()
    {
        var attr = (System.Runtime.InteropServices.DefaultDllImportSearchPathsAttribute?)System.Attribute.GetCustomAttribute(
            typeof(AppLauncher).Assembly, typeof(System.Runtime.InteropServices.DefaultDllImportSearchPathsAttribute));
        Assert.NotNull(attr);
        Assert.Equal(System.Runtime.InteropServices.DllImportSearchPath.System32, attr!.Paths);
    }
}

public class NotificationTextTests
{
    [Fact]
    public void AllFields_AreCleaned()
    {
        const char rlo = (char)0x202E, zwsp = (char)0x200B, lineSep = (char)0x2028;
        var (app, title, body) = NotificationText.Build("Tele" + rlo + "gram",
            new[] { "Иван" + zwsp, "строка1" + lineSep + "строка2", "ещё" });
        Assert.Equal("Tele gram", app);
        Assert.Equal("Иван", title);
        Assert.Equal("строка1 строка2 ещё", body);
    }

    [Fact]
    public void Lengths_AreLimited_EmptyBodyIsNull()
    {
        var (app, title, body) = NotificationText.Build(new string('a', 500), new[] { new string('t', 5000), ((char)0x200B).ToString() });
        Assert.Equal(LocalApiMessages.MaxAppLength, app.Length);
        Assert.Equal(LocalApiMessages.MaxTitleLength, title.Length);
        Assert.Null(body);
        Assert.Equal("App", NotificationText.Build("App", System.Array.Empty<string>()).Title);
    }
}

public class Tv108PublisherIdTests
{
    [Theory]
    [InlineData("8wekyb3d8bbwe", true)]
    [InlineData("zpdnekdrzrea0", true)]
    [InlineData("Photos", false)]
    [InlineData("abcdefghijklm", false)]
    public void PublisherId_Detected(string s, bool expected) => Assert.Equal(expected, AppLauncher.IsPublisherId(s));

    [Fact]
    public void PublisherHash_IsNotGuessedAsProcessName()
    {
        var names = AppLauncher.GuessProcessNames("Microsoft.Windows.Photos_8wekyb3d8bbwe!App").ToArray();
        Assert.DoesNotContain("8wekyb3d8bbwe", names);
        Assert.Contains("Photos", names);
    }
}
