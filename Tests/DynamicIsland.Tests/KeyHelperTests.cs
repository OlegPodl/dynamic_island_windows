using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.CompilerServices;
using System.Security.Principal;
using System.Threading.Tasks;
using DynamicIsland.Core;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class KeyHelperProtocolTests
{
    [Theory]
    [InlineData("S-1-5-21-1-2-3-1001", "DynamicIsland.KeyHelper.S-1-5-21-1-2-3-1001")]
    [InlineData("", "")]
    [InlineData(null, "")]
    [InlineData(@"S-1-5\..\x", "")]          // обход папки/пробелы/знаки в имени канала не пропускаем
    [InlineData("S-1-5 21", "")]
    public void PipeName_OnlyPlainSid(string? sid, string expected) => Assert.Equal(expected, KeyHelperProtocol.PipeName(sid));

    [Fact]
    public void PipeName_TooLong_Rejected() => Assert.Equal("", KeyHelperProtocol.PipeName("S-" + new string('1', 100)));

    [Fact]
    public void Sddl_GivesAccessOnlyToUserAndSystem()
    {
        var d = KeyHelperProtocol.PipeSddl("S-1-5-21-9");
        Assert.Equal("D:(A;;GR;;;S-1-5-21-9)(A;;GA;;;SY)", d);
        Assert.DoesNotContain("GW", d); // клиенту писать в канал помощника нельзя
        Assert.DoesNotContain("WD", d); // не Everyone
        Assert.DoesNotContain(";;;AU", d); // и не «все вошедшие»
    }

    [Fact]
    public void EveryAction_RoundTrips_AndGarbageIsRejected()
    {
        foreach (var a in Enum.GetValues<InterceptAction>())
        {
            if (a == InterceptAction.None) { Assert.False(KeyHelperProtocol.ShouldSend(a)); continue; }
            Assert.True(KeyHelperProtocol.ShouldSend(a));
            Assert.True(KeyHelperProtocol.TryDecode(KeyHelperProtocol.Encode(a), out var back));
            Assert.Equal(a, back);
        }
        foreach (var bad in new[] { 0, 7, 8, 100, 255, -1 }) Assert.False(KeyHelperProtocol.TryDecode(bad, out _));
    }

    [Fact]
    public void Decide_Matches_Policy()
    {
        var open = new InterceptResult(false, true, InterceptAction.OpenStart);
        Assert.Equal(new InterceptDecision(false, true, InterceptAction.OpenStart, false), InterceptDecision.Decide(open, false, false));
        Assert.True(InterceptDecision.Decide(open, true, false).ResetAndPass);   // игра
        Assert.True(InterceptDecision.Decide(open, false, true).ResetAndPass);   // окно выше нас
        var sw = new InterceptResult(true, false, InterceptAction.SwitcherNext);
        Assert.Equal(new InterceptDecision(false, false, InterceptAction.SwitcherNext, true), InterceptDecision.Decide(sw, true, true)); // уже открытый не режем
        Assert.Equal(new InterceptDecision(false, false, InterceptAction.None, false), InterceptDecision.Decide(InterceptResult.Pass, true, true));
    }

    [Fact]
    public void Locator_ProgramFiles_AndBenchOverrideOnlyInBench()
    {
        Func<string, string?> env = n => n == KeyHelperLocator.BenchPathVariable ? @"C:\x\helper.exe" : null;
        Assert.Equal(Path.Combine(@"C:\Program Files", "DynamicIsland", KeyHelperProtocol.HelperExeName), KeyHelperLocator.ExpectedPath(env, false, @"C:\Program Files"));
        Assert.Equal(@"C:\x\helper.exe", KeyHelperLocator.ExpectedPath(env, true, @"C:\Program Files"));
        Assert.Null(KeyHelperLocator.ExpectedPath(_ => null, false, ""));
        Assert.Equal(Path.Combine(@"C:\PF", "DynamicIsland", KeyHelperProtocol.HelperExeName), KeyHelperLocator.ExpectedPath(_ => "relative\\h.exe", true, @"C:\PF")); // не абсолютный — игнорируем
        Assert.True(KeyHelperLocator.SamePath(@"C:\A\b.exe", @"c:\a\..\a\B.EXE"));
        Assert.False(KeyHelperLocator.SamePath(@"C:\A\b.exe", @"C:\A\c.exe"));
        Assert.False(KeyHelperLocator.SamePath(null, @"C:\A\c.exe"));
    }
}

public class KeyHelperClientTests
{
    // своё имя канала на каждый тест: настоящий помощник на машине (держит боевое имя) тестам не мешает
    private static string Name() => "DynamicIsland.KeyHelper.Test." + Guid.NewGuid().ToString("N");

    [Fact]
    public async Task Client_Receives_Actions_And_Ignores_Garbage_Then_Reports_Loss()
    {
        // «помощник» — этот же процесс (тест-хост), его путь и есть ожидаемый
        var pn = Name();
        using var server = new NamedPipeServerStream(pn, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var got = new System.Collections.Concurrent.ConcurrentQueue<InterceptAction>();
        var lost = new TaskCompletionSource();
        var accept = server.WaitForConnectionAsync();
        using var client = KeyHelperClient.TryConnect(Environment.ProcessPath!, a => got.Enqueue(a), () => lost.TrySetResult(), pn);
        await accept;
        Assert.NotNull(client);
        await server.WriteAsync(new byte[] { KeyHelperProtocol.Encode(InterceptAction.OpenStart), 0, 99, KeyHelperProtocol.Encode(InterceptAction.SwitcherCommit) });
        await server.FlushAsync();
        await WaitUntil(() => got.Count >= 2);
        Assert.Equal(new[] { InterceptAction.OpenStart, InterceptAction.SwitcherCommit }, got.ToArray());
        server.Dispose(); // помощник закрылся
        Assert.True(await Task.WhenAny(lost.Task, Task.Delay(3000)) == lost.Task);
    }

    [Fact]
    public async Task Client_Refuses_Server_That_Is_Not_The_Expected_File()
    {
        var pn = Name();
        using var server = new NamedPipeServerStream(pn, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        _ = server.WaitForConnectionAsync();
        using var c = KeyHelperClient.TryConnect(@"C:\Program Files\DynamicIsland\" + KeyHelperProtocol.HelperExeName, _ => { }, () => { }, pn);
        Assert.Null(c); // сервер — тест-хост, а не файл помощника
        await Task.CompletedTask;
    }

    [Fact]
    public void Client_Without_Helper_Returns_Null_Quickly()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        using var c = KeyHelperClient.TryConnect(@"C:\x\h.exe", _ => { }, () => { });
        Assert.Null(c);
        Assert.True(sw.ElapsedMilliseconds < 2000);
    }

    private static async Task WaitUntil(Func<bool> cond)
    {
        for (int i = 0; i < 60 && !cond(); i++) await Task.Delay(50);
    }
}

public class KeyHelperWiringTests
{
    private static string Src(string rel, [CallerFilePath] string here = "") => File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", rel))).Replace("\r\n", "\n");

    [Fact]
    public void Pill_Never_Passes_A_Test_Pipe_Name()
    {
        // имя канала для тестов не должно просачиваться в боевой вызов: пилюля всегда ходит на канал по SID
        Assert.Contains("KeyHelperClient.TryConnect(path, a => Raise(a), () => _post(() => OnHelperLost(c)));", Src("Services/KeyInterceptService.cs"));
    }

    [Fact]
    public void Helper_Allows_Pill_To_Set_Foreground_Before_Each_Action()
    {
        // живой тест владельца: Alt+Tab через помощника — окно не выходит вперёд, кнопка мигает (ввод получил помощник, SetForegroundWindow зовёт пилюля)
        var h = Src("KeyHelper/Program.cs");
        Assert.Contains("private static extern int AllowSetForegroundWindow(uint pid);", h);
        Assert.Contains("GetNamedPipeClientProcessId(pipe, out uint cpid)", h);           // PID берём у канала, не у клиента
        Assert.Contains("if (cp != 0) AllowSetForegroundWindow(cp);", h);
        Assert.True(h.IndexOf("AllowSetForegroundWindow(cp);", StringComparison.Ordinal) < h.IndexOf("Enqueue(d.Action);", StringComparison.Ordinal)); // право раньше, чем пилюля узнает о действии
        Assert.Contains("_clientPid = 0;", h);                                              // после отключения права никому
    }

    private static string WindowListSrc() => Src("Interop/WindowList.cs").Replace("\r\n", "\n");

    [Fact]
    public void Pill_Activation_Nudges_Input_When_Foreground_Is_Denied()
    {
        var w = WindowListSrc();
        Assert.Contains("Tap(KeyMask);\n            if (SetForegroundWindow(h) && await WaitForeground(h, gen, sw, 80)) { Log.Write(\"switch: foreground after nudge\"); return; }", w); // сначала толчок 0xE8 и проверка
        Assert.Contains("keybd_event(vk, 0, KeyUp, UIntPtr.Zero);", w);
        Assert.Contains("private static readonly byte KeyMask = (byte)KeyIntercept.VkMask;", w);
    }

    [Fact]
    public void Pill_Activation_Waits_For_Foreground_Before_Any_Nudge()
    {
        // живой замер (keywatch): первый SetForegroundWindow удавался, но GetForegroundWindow сразу показывал старое окно → лишний толчок 0xE8 шёл в НОВОЕ окно
        var w = WindowListSrc();
        Assert.Contains("if (firstOk && await WaitForeground(h, gen, sw, 50)) return;", w);
        Assert.Contains("if (GetForegroundWindow() == h) return true;\n            if (gen != Volatile.Read(ref _activations) || sw.ElapsedMilliseconds >= untilMs) return GetForegroundWindow() == h;\n            await Task.Delay(10);", w);
    }

    [Fact]
    public void Pill_Activation_Never_Blocks_The_UI_Thread()
    {
        // TV-151: на потоке UI — один быстрый SetForegroundWindow; ожидание и толчки — в фоне, без Sleep/Wait/Result и без отдельного потока
        var w = WindowListSrc();
        var activate = w.Substring(w.IndexOf("public static bool Activate(SwitchWindow w)", StringComparison.Ordinal));
        activate = activate.Substring(0, activate.IndexOf("private static int _activations", StringComparison.Ordinal));
        Assert.Contains("bool ok = SetForegroundWindow(h);\n        if (ok && GetForegroundWindow() == h) return true;\n        _ = Settle(h, ok, gen, fg0);\n        return true;", activate);
        Assert.DoesNotContain("Thread.Sleep", w);
        Assert.DoesNotContain(".Wait(", w);
        Assert.DoesNotContain(".Result", w);
        Assert.DoesNotContain("GetAwaiter().GetResult", w);
        Assert.DoesNotContain("new Thread", w);
        Assert.DoesNotContain("Task.Run", w);
        Assert.DoesNotContain("Tap(", activate);                 // толчки не на потоке UI
        Assert.DoesNotContain("keybd_event", activate);
    }

    [Fact]
    public void Pill_Activation_Does_Not_Nudge_If_The_User_Changed_The_Window()
    {
        // nit pentester: за ~100 мс человек мог сам кликнуть в другое окно/начать печатать — маскированный Alt совпал бы с его буквой
        var w = WindowListSrc();
        Assert.Contains("var fg0 = GetForegroundWindow();", w);
        Assert.Contains("_ = Settle(h, ok, gen, fg0);", w);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(w, "gen != Volatile\\.Read\\(ref _activations\\) \\|\\| UserMoved\\(fg0, h\\)\\) return;").Count); // перед толчком 0xE8 и перед Alt
        Assert.Contains("return f != IntPtr.Zero && f != fg0 && f != h;", w);
    }

    [Fact]
    public void Pill_Activation_Budget_Is_Small_And_A_Newer_Activation_Cancels_The_Old_One()
    {
        Assert.True(DynamicIsland.Interop.WindowList.BudgetMs <= 100);
        var w = WindowListSrc();
        Assert.Contains("var ok = SetForegroundWindow(h) && await WaitForeground(h, gen, sw, BudgetMs);", w);   // последний шаг упирается в общий бюджет
        Assert.Contains("var gen = Interlocked.Increment(ref _activations);", w);
        // каждый шаг фоновой задачи сверяет «поколение»: запрошено другое окно — чужую активацию не портим
        Assert.True(System.Text.RegularExpressions.Regex.Matches(w, "gen != Volatile\\.Read\\(ref _activations\\)").Count >= 3);
    }

    [Fact]
    public void Pill_Activation_Never_Taps_Alt_Alone()
    {
        // живой тест владельца: одиночный Alt включал меню окна — первый напечатанный после Alt+Tab символ пропадал.
        // Alt допустим только внутри «маски» (Alt вниз → 0xE8 вниз/вверх → Alt вверх).
        var w = Src("Interop/WindowList.cs");
        int down = w.IndexOf("keybd_event(KeyAlt, 0, 0, UIntPtr.Zero);", StringComparison.Ordinal);
        int mask = w.IndexOf("Tap(KeyMask);", down, StringComparison.Ordinal);
        int up = w.IndexOf("keybd_event(KeyAlt, 0, KeyUp, UIntPtr.Zero);", StringComparison.Ordinal);
        Assert.True(down > 0 && mask > down && up > mask);
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(w, "keybd_event\\(KeyAlt,").Count - 1); // ровно две строки с Alt (вниз и вверх)
        Assert.DoesNotContain("0x12 }", w);
    }

    [Fact]
    public void Helper_Is_One_Way_And_Does_Nothing_Else()
    {
        var h = Src("KeyHelper/Program.cs");
        // не запускает, не ходит в сеть, не пишет файлы и журнал
        foreach (var bad in new[] { "Process.Start", "CreateProcess", "ShellExecute", "System.Net", "HttpClient", "Socket", "File.", "Directory.", "Log.Write", "LoadLibrary", "Assembly.Load" })
            Assert.DoesNotContain(bad, h);
        // канал: только этот пользователь и система, чужой сервер не допускаем, удалённых клиентов нет
        Assert.Contains("0x00080000", h);                   // FILE_FLAG_FIRST_PIPE_INSTANCE
        Assert.Equal(1, h.Split("CreateNamedPipeW(np").Length - 1); // экземпляр создаётся один раз и живёт: имя не освобождается между клиентами
        Assert.DoesNotContain("first ? 0x00080000u", h);
        Assert.Contains("[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]", h);
        Assert.Contains("SetDefaultDllDirectories(0x00000800)", h);
        Assert.Contains("0x8, 1, 64, 64, 0, &sa", h);      // PIPE_REJECT_REMOTE_CLIENTS, один экземпляр
        Assert.Contains("KeyHelperProtocol.PipeSddl(sid)", h);
        // байты клиента не разбираются: прочитанное значение нигде не используется
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(h, @"\brb\b").Count); // объявление и один ReadFile(&rb) — значение не читается
        Assert.Contains("Local\\\\DynamicIsland.KeyHelper", h); // один помощник на пользователя
    }

    [Fact]
    public void Helper_Shares_Automaton_And_Decision_With_Pill()
    {
        var proj = Src("KeyHelper/DynamicIsland.KeyHelper.csproj");
        foreach (var f in new[] { "KeyIntercept.cs", "KeyHelperProtocol.cs", "FullscreenRules.cs", "IdleTime.cs" }) Assert.Contains(f, proj);
        Assert.Contains("<PublishAot>true</PublishAot>", proj);
        Assert.Contains("InterceptDecision.Decide(r, _fsAtDown, _higherAtDown)", Src("KeyHelper/Program.cs"));
        Assert.Contains("InterceptDecision.Decide(r, _fsAtDown, _higherAtDown)", Src("Services/KeyInterceptService.cs"));
    }

    [Fact]
    public void Client_Only_Reads_From_Helper()
    {
        var c = Src("Services/KeyHelperClient.cs");
        Assert.Contains("PipeDirection.In, PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous", c); // писать в помощника пилюле нечем
        Assert.DoesNotContain("WriteAsync", c);
        Assert.DoesNotContain(".Write(", c);
    }

    [Fact]
    public void Pill_Excludes_Helper_Project_And_Wires_Locator()
    {
        Assert.Contains("<Compile Remove=\"KeyHelper\\**\" />", Src("DynamicIsland.csproj"));
        Assert.Contains("KeyHelperLocator.ExpectedPath(Environment.GetEnvironmentVariable, BenchMode.IsOn", Src("App.xaml.cs"));
    }

    [Fact]
    public void Service_Prefers_Helper_And_Falls_Back_To_Own_Hook()
    {
        var s = Src("Services/KeyInterceptService.cs");
        Assert.Contains("if (TryAttachHelperLocked()) return;", s);           // помощник первым
        Assert.Contains("StartOwnHookLocked();\n                ScheduleHelperRetryLocked();", s); // нет помощника — свой хук и три одноразовые попытки
        Assert.Contains("StartOwnHookLocked();\n            ScheduleHelperRetryLocked();", s);     // обрыв канала — свой хук
        Assert.Contains("toJoin = StopOwnHookLocked(); // помощник взял перехват", s); // не два Start сразу
        Assert.Contains("new[] { 10, 30, 90 }", s);
        Assert.DoesNotContain("new Timer", s);
    }
}


public class BenchInjectTests
{
    private const ulong M = BenchInject.QaMarker;

    [Fact] public void AllFiveConditions_Accept() => Assert.True(BenchInject.IsQaKey(true, M, true, "1", true));

    [Theory]
    [InlineData(false, M, true, "1", true)]    // не программный ввод
    [InlineData(true, 0UL, true, "1", true)]   // без метки
    [InlineData(true, 0xE8UL, true, "1", true)]// метка не наша (например маска пилюли)
    [InlineData(true, M, false, "1", true)]    // не стенд
    [InlineData(true, M, true, null, true)]    // нет флага
    [InlineData(true, M, true, "0", true)]
    [InlineData(true, M, true, "true", true)]
    [InlineData(true, M, true, "1", false)]    // Release
    public void AnyMissingCondition_Rejects(bool inj, ulong extra, bool bench, string? flag, bool debug) =>
        Assert.False(BenchInject.IsQaKey(inj, extra, bench, flag, debug));

    [Fact]
    public void Marker_Is_QABENCH1()
    {
        var b = BitConverter.GetBytes(BenchInject.QaMarker);
        Assert.Equal("QABENCH1", System.Text.Encoding.ASCII.GetString(b));
    }

    [Fact]
    public void Only_Debug_Own_Hook_Reads_It_Helper_And_Release_Never()
    {
        var svc = Src("Services/KeyInterceptService.cs").Replace("\r\n", "\n");
        // и поле, и вызов — только внутри #if DEBUG … #endif
        Assert.Contains("#if DEBUG\n                if (QaInject && BenchInject.IsQaKey(injected, (ulong)k.dwExtraInfo, true, \"1\", true)) injected = false;", svc);
        Assert.Contains("#if DEBUG\n    private static readonly bool QaInject = BenchMode.IsOn && Environment.GetEnvironmentVariable(BenchInject.Variable) == \"1\";\n#endif", svc);
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(svc, "BenchInject\\.IsQaKey").Count);
        // в помощнике (Program Files, NativeAOT) нет ни флага, ни метки
        var h = Src("KeyHelper/Program.cs");
        Assert.DoesNotContain("BENCH_INJECT", h);
        Assert.DoesNotContain("BenchInject", h);
        Assert.DoesNotContain("QaMarker", h);
        Assert.DoesNotContain("BenchInject", Src("Services/KeyHelperClient.cs"));
        // и больше нигде в рабочем коде
        foreach (var f in new[] { "Services/KeyHelperSetup.cs", "Interop/WindowList.cs", "Core/KeyIntercept.cs", "Core/KeyHelperProtocol.cs" })
            Assert.DoesNotContain("BenchInject", Src(f));
    }

    private static string Src(string rel, [CallerFilePath] string here = "") => File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", rel))).Replace("\r\n", "\n");
}
