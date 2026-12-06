using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>Релизная сборка: без сжатия в одном файле (память), хук с обрезкой, распакованный релиз регистрируется из своей папки.</summary>
public class Tv89Tests
{
    private static string Read(string relative, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative)));

    [Fact]
    public void Publish_NeverCompressesSingleFile()
    {
        var s = Read("publish.ps1");
        Assert.DoesNotContain("EnableCompressionInSingleFile=$sc", s);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(s, "EnableCompressionInSingleFile=false").Count);
    }

    [Fact]
    public void Publish_HookTrimmedWhenSelfContained()
    {
        var s = Read("publish.ps1");
        var hook = s[s.IndexOf("DynamicIsland.Hook.csproj", StringComparison.Ordinal)..];
        Assert.Contains("PublishTrimmed=$sc", hook);
        Assert.DoesNotContain("PublishTrimmed", s[..s.IndexOf("DynamicIsland.Hook.csproj", StringComparison.Ordinal)]);
    }

    [Fact]
    public void HookPids_AddedWithoutReflectionOverload()
    {
        // JsonArray.Add<T> несовместим с обрезкой (IL2026): числа кладём готовыми JsonNode
        var s = Read("Hook/Program.cs");
        Assert.Contains("JsonNode? n = JsonValue.Create(pid)", s);
        Assert.DoesNotContain("pids.Add(pid)", s);
    }

    [Fact]
    public void Register_DefaultsToScriptFolderWhenExeIsNextToIt()
    {
        var s = Read("register-package.ps1");
        Assert.Contains("Test-Path (Join-Path $PSScriptRoot 'DynamicIsland.exe')", s);
    }

    [Fact]
    public void Readme_HasInstallFromRelease()
    {
        var s = Read("README.md");
        Assert.Contains("## Установка из релиза", s);
        Assert.Contains(@"%LOCALAPPDATA%\Programs\DynamicIsland", s);
        Assert.DoesNotContain(@"C:\Tools", s);
        Assert.Contains(@".\register-package.ps1", s);
        Assert.Contains("SmartScreen", s);
        Assert.Contains("Get-FileHash", s);
        Assert.Contains("install-claude-hooks", s[s.IndexOf("## Установка из релиза", StringComparison.Ordinal)..]);
    }
}
