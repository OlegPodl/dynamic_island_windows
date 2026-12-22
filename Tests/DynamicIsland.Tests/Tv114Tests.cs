using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using DynamicIsland.Core;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv114PipeNameTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "di-tv114-" + Guid.NewGuid().ToString("N"));
    private string File_ => Path.Combine(_dir, "api.pipe");
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void NewPipeName_IsRandom_AndWellFormed()
    {
        var names = Enumerable.Range(0, 50).Select(_ => ApiClient.NewPipeName()).ToArray();
        Assert.Equal(50, names.Distinct().Count());
        Assert.All(names, n => Assert.Matches(@"^DynamicIsland\.[0-9a-f]{32}$", n));
        Assert.DoesNotContain(names, n => n.Contains(System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value));
    }

    [Fact]
    public void Publish_Read_RoundTrip()
    {
        var n = ApiClient.NewPipeName();
        Assert.True(ApiClient.PublishPipeName(n, File_));
        Assert.Equal(n, ApiClient.ReadPipeName(File_));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("DynamicIsland.Api")]
    [InlineData("DynamicIsland.Api.S-1-5-21-1")]
    [InlineData(@"..\evil")]
    [InlineData("DynamicIsland.0123456789abcdef0123456789abcdef\nx")]
    [InlineData("DynamicIsland.0123456789ABCDEF0123456789abcdef")]
    [InlineData("DynamicIsland.0123456789abcdef0123456789abcde")]
    public void Read_RejectsNonNames(string content)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(File_, content);
        Assert.Null(ApiClient.ReadPipeName(File_));
    }

    [Fact] public void Read_MissingFile_IsNull() => Assert.Null(ApiClient.ReadPipeName(File_));

    [Fact]
    public void Unpublish_OnlyOwnName()
    {
        var mine = ApiClient.NewPipeName(); var other = ApiClient.NewPipeName();
        ApiClient.PublishPipeName(other, File_);
        ApiClient.UnpublishPipeName(mine, File_);
        Assert.Equal(other, ApiClient.ReadPipeName(File_));
        ApiClient.UnpublishPipeName(other, File_);
        Assert.False(File.Exists(File_));
    }

    [Fact]
    public async Task Server_PublishesName_ClientReadsIt_AndMessageArrives()
    {
        var got = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        string name;
        using (var server = new LocalApiServer(ApiClient.NewPipeName(), TimeSpan.FromSeconds(2), File_))
        {
            server.MessageReceived += m => got.TrySetResult(m);
            server.Start();
            name = "";
            for (int i = 0; i < 50 && (name = ApiClient.ReadPipeName(File_) ?? "") == ""; i++) await Task.Delay(50);
            Assert.NotEqual("", name);
            Assert.Equal(ApiClient.Result.Sent, ApiClient.Send("{\"type\":\"notify\",\"title\":\"hi\"}", name));
            Assert.Equal("hi", (await got.Task.WaitAsync(TimeSpan.FromSeconds(5))).GetProperty("title").GetString());
        }
        Assert.False(File.Exists(File_)); // Dispose убрал файл
    }

    [Fact]
    public void NoPipe_SendIsNotRunning_Fast()
    {
        var sw = Stopwatch.StartNew();
        Assert.Null(ApiClient.ReadPipeName(File_));
        Assert.Equal(ApiClient.Result.NotRunning, ApiClient.Send("{}", ApiClient.NewPipeName())); // имени в файле нет, канала с чужим именем тоже
        Assert.True(sw.ElapsedMilliseconds < 500);
    }

    [Fact]
    public void Client_UsesIdentificationLevel()
    {
        var src = File.ReadAllText(RepoFile("Core/ApiClient.cs"));
        Assert.Contains("TokenImpersonationLevel.Identification", src);
    }

    private static string RepoFile(string relative, [System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative));
}
