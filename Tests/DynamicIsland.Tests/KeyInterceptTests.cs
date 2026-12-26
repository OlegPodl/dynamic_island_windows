using System;
using System.IO;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class KeyInterceptTests
{
    private const int Win = KeyIntercept.VkLWin, Alt = KeyIntercept.VkLMenu, Tab = KeyIntercept.VkTab, Esc = KeyIntercept.VkEscape,
        Shift = KeyIntercept.VkLShift, Ctrl = KeyIntercept.VkLControl, KeyS = 0x53;
    private long _t;

    private InterceptResult Down(KeyIntercept k, int vk, int dt = 10) { _t += dt; return k.OnKey(vk, true, false, _t); }
    private InterceptResult Up(KeyIntercept k, int vk, int dt = 10) { _t += dt; return k.OnKey(vk, false, false, _t); }

    [Fact]
    public void Single_Win_Opens_Start_Masks_And_Passes_Both_Edges()
    {
        var k = new KeyIntercept();
        var d = Down(k, Win);
        Assert.Equal(InterceptResult.Pass, d); // Win-down всегда пропускаем
        var u = Up(k, Win);
        Assert.Equal(InterceptAction.OpenStart, u.Action);
        Assert.True(u.InjectMask);
        Assert.False(u.Swallow); // Win-up пропускаем: Win не залипнет
    }

    [Theory]
    [InlineData(KeyS)]            // Win+S
    [InlineData(0x45)]            // Win+E
    [InlineData(KeyIntercept.VkTab)] // Win+Tab
    [InlineData(0x70)]            // Win+F1
    public void Win_Plus_Key_Is_Combination(int key)
    {
        var k = new KeyIntercept();
        Down(k, Win);
        Assert.Equal(InterceptResult.Pass, Down(k, key));
        Up(k, key);
        Assert.Equal(InterceptResult.Pass, Up(k, Win));
    }

    [Fact]
    public void Win_Plus_Alt_Letter_Is_Combination()
    {
        var k = new KeyIntercept(); // наши Win+Alt+S/A
        Down(k, Win); Down(k, Alt); Down(k, KeyS); Up(k, KeyS); Up(k, Alt);
        Assert.Equal(InterceptResult.Pass, Up(k, Win));
    }

    [Fact]
    public void Win_Plus_Modifier_Alone_Is_Combination()
    {
        var k = new KeyIntercept();
        Down(k, Win); Down(k, Shift); Up(k, Shift);
        Assert.Equal(InterceptResult.Pass, Up(k, Win));
        var k2 = new KeyIntercept();
        Down(k2, Ctrl); Down(k2, Win); Up(k2, Win); // Win при уже зажатом Ctrl
        Assert.Equal(InterceptResult.Pass, Up(k2, Ctrl));
        Down(k2, Win);
        Assert.Equal(InterceptAction.OpenStart, Up(k2, Win).Action); // следующее одиночное — снова чистое
    }

    [Fact]
    public void Long_Hold_Is_Not_A_Tap()
    {
        var k = new KeyIntercept();
        Down(k, Win);
        Assert.Equal(InterceptResult.Pass, Up(k, Win, KeyIntercept.WinHoldMs + 1));
    }

    [Fact]
    public void Auto_Repeat_Down_Does_Not_Break_Single_Win()
    {
        var k = new KeyIntercept();
        Down(k, Win); Down(k, Win); // автоповтор
        // автоповтор означает удержание: это не одиночное быстрое нажатие
        Assert.Equal(InterceptResult.Pass, Up(k, Win));
    }

    [Fact]
    public void Injected_Keys_Are_Ignored()
    {
        var k = new KeyIntercept();
        k.OnKey(Win, true, false, 0);
        k.OnKey(KeyIntercept.VkMask, true, true, 5); // наш 0xE8 или чужая вставка
        Assert.Equal(InterceptAction.OpenStart, k.OnKey(Win, false, false, 10).Action);
    }

    [Fact]
    public void Alt_Tab_Opens_Swallows_Tab_And_Steps()
    {
        var k = new KeyIntercept();
        Assert.Equal(InterceptResult.Pass, Down(k, Alt));
        var o = Down(k, Tab);
        Assert.True(o.Swallow); Assert.Equal(InterceptAction.OpenSwitcher, o.Action);
        Assert.True(Up(k, Tab).Swallow);                       // отпускание съеденного Tab тоже съедаем
        var n = Down(k, Tab);
        Assert.True(n.Swallow); Assert.Equal(InterceptAction.SwitcherNext, n.Action);
        Up(k, Tab);
        Down(k, Shift);
        Assert.Equal(InterceptAction.SwitcherPrev, Down(k, Tab).Action);
        Up(k, Tab); Up(k, Shift);
        Assert.True(k.SwitcherOpen);
    }

    [Fact]
    public void Alt_Up_Commits_And_Masks_Alt_Menu()
    {
        var k = new KeyIntercept();
        Down(k, Alt); Down(k, Tab); Up(k, Tab);
        var u = Up(k, Alt);
        Assert.Equal(InterceptAction.SwitcherCommit, u.Action);
        Assert.True(u.InjectMask);
        Assert.False(u.Swallow); // Alt всегда пропускаем
        Assert.False(k.SwitcherOpen);
        Assert.False(k.Busy);
    }

    [Fact]
    public void Esc_Cancels_And_Alt_Up_Still_Masked_But_Not_Committed()
    {
        var k = new KeyIntercept();
        Down(k, Alt); Down(k, Tab); Up(k, Tab);
        var e = Down(k, Esc);
        Assert.True(e.Swallow); Assert.Equal(InterceptAction.SwitcherCancel, e.Action);
        Assert.True(Up(k, Esc).Swallow);
        var u = Up(k, Alt);
        Assert.Equal(InterceptAction.None, u.Action);
        Assert.True(u.InjectMask);
    }

    [Fact]
    public void Esc_Without_Switcher_Passes()
    {
        var k = new KeyIntercept();
        Assert.Equal(InterceptResult.Pass, Down(k, Esc));
        Assert.Equal(InterceptResult.Pass, Up(k, Esc));
    }

    [Fact]
    public void Alt_Alone_And_Other_Alt_Combos_Are_Untouched()
    {
        var k = new KeyIntercept();
        Down(k, Alt);
        Assert.Equal(InterceptResult.Pass, Down(k, 0x46)); // Alt+F
        Up(k, 0x46);
        var u = Up(k, Alt);
        Assert.Equal(InterceptResult.Pass, u); // без Tab никакой маски
    }

    [Fact]
    public void Tab_Without_Alt_And_Ctrl_Alt_Tab_And_Win_Tab_Pass()
    {
        var k = new KeyIntercept();
        Assert.Equal(InterceptResult.Pass, Down(k, Tab));
        Up(k, Tab);
        Down(k, Ctrl); Down(k, Alt);
        Assert.Equal(InterceptResult.Pass, Down(k, Tab)); // Ctrl+Alt+Tab — системный
        Assert.False(k.SwitcherOpen);
    }

    [Fact]
    public void Tab_Up_Of_Unswallowed_Tab_Passes()
    {
        var k = new KeyIntercept();
        Down(k, Tab);
        Assert.Equal(InterceptResult.Pass, Up(k, Tab));
    }

    [Fact]
    public void Resync_Releases_Stuck_Win_Alt_And_Closes_Switcher()
    {
        var k = new KeyIntercept();
        Down(k, Win);
        Assert.True(k.Busy);
        Assert.Equal(InterceptAction.None, k.Resync(_ => false)); // Win-up потерян (блокировка)
        Assert.False(k.Busy);
        Down(k, Alt); Down(k, Tab);
        Assert.Equal(InterceptAction.SwitcherCancel, k.Resync(_ => false)); // Alt-up потерян
        Assert.False(k.SwitcherOpen);
        Assert.False(k.Busy);
        // после сброса Tab без Alt уже обычный
        Assert.Equal(InterceptResult.Pass, Down(k, Tab));
    }

    [Fact]
    public void Resync_Keeps_State_While_Keys_Really_Down()
    {
        var k = new KeyIntercept();
        Down(k, Alt); Down(k, Tab);
        Assert.Equal(InterceptAction.None, k.Resync(vk => vk is Alt or Tab));
        Assert.True(k.SwitcherOpen);
    }

    [Fact]
    public void Reset_Cancels_Open_Switcher()
    {
        var k = new KeyIntercept();
        Down(k, Alt); Down(k, Tab);
        Assert.Equal(InterceptAction.SwitcherCancel, k.Reset());
        Assert.False(k.Busy);
        Assert.Equal(InterceptAction.None, new KeyIntercept().Reset());
    }

    [Fact]
    public void Win_Down_During_Alt_Tab_Does_Not_Open_Start()
    {
        var k = new KeyIntercept();
        Down(k, Alt); Down(k, Tab); Up(k, Tab);
        Down(k, Win);
        Assert.Equal(InterceptResult.Pass, Up(k, Win));
    }

    [Fact]
    public void Second_Single_Win_After_Combination_Works()
    {
        var k = new KeyIntercept();
        Down(k, Win); Down(k, KeyS); Up(k, KeyS); Up(k, Win);
        Down(k, Win);
        Assert.Equal(InterceptAction.OpenStart, Up(k, Win).Action);
    }
    private InterceptResult DownR(KeyIntercept k, int vk, Func<int, bool> isDown) { _t += 10; return k.OnKey(vk, true, false, _t, null, isDown); }

    [Fact]
    public void Lost_Win_Up_After_Win_L_Does_Not_Break_Alt_Tab()
    {
        var k = new KeyIntercept();
        Down(k, Win); Down(k, 0x4C); // Win+L, Win-up потерян на экране блокировки
        DownR(k, Alt, _ => false);
        Assert.Equal(InterceptAction.OpenSwitcher, Down(k, Tab).Action);
    }

    [Fact]
    public void Win_Autorepeat_Resync_Of_Stuck_Alt_Still_Closes_Switcher()
    {
        var k = new KeyIntercept();
        Down(k, Alt); Down(k, Tab); // переключатель открыт
        DownR(k, Win, vk => vk is Alt or Win);  // Win нажат при зажатом Alt — Alt по железу ещё держат
        Assert.True(k.SwitcherOpen); // Alt-up потом теряется
        var r = DownR(k, Win, vk => vk is Win);   // автоповтор Win; Alt по железу отпущен
        Assert.Equal(InterceptAction.SwitcherCancel, r.Action);
        Assert.False(k.SwitcherOpen);
    }

    [Fact]
    public void Lost_Releases_After_Ctrl_Alt_Del_Do_Not_Break_Win_And_Alt_Tab()
    {
        var k = new KeyIntercept();
        Down(k, Ctrl); Down(k, Alt); // Ctrl+Alt+Del, отпускания потеряны
        DownR(k, Win, _ => false);
        Assert.Equal(InterceptAction.OpenStart, Up(k, Win).Action);
        Up(k, Alt); // всё отпущено по-настоящему
        DownR(k, Alt, _ => false);
        Assert.Equal(InterceptAction.OpenSwitcher, Down(k, Tab).Action);
    }

    [Fact]
    public void Lost_Tab_Up_Does_Not_Swallow_Next_Plain_Tab_Release()
    {
        var k = new KeyIntercept();
        Down(k, Alt); Assert.True(Down(k, Tab).Swallow); // Tab-up потерян
        Up(k, Alt);
        Assert.False(Down(k, Tab).Swallow);             // обычный Tab проходит
        Assert.False(Up(k, Tab).Swallow);               // и его отпускание тоже
    }

    [Fact]
    public void Lost_Esc_Up_Does_Not_Swallow_Next_Plain_Esc_Release()
    {
        var k = new KeyIntercept();
        Down(k, Alt); Down(k, Tab); Assert.True(Down(k, Esc).Swallow); // Esc-up потерян
        Up(k, Alt);
        Assert.False(Down(k, Esc).Swallow);
        Assert.False(Up(k, Esc).Swallow);
    }

    [Fact]
    public void Resync_Does_Not_Touch_Key_Of_The_Event_Itself()
    {
        var k = new KeyIntercept();
        Down(k, Alt); Down(k, Tab);
        // автоповтор Alt-down при реально зажатом Alt: даже если GetAsyncKeyState соврёт «отпущен», переключатель не закрываем
        Assert.Equal(InterceptAction.None, DownR(k, Alt, _ => false).Action);
        Assert.True(k.SwitcherOpen);
    }

}

public class KeyInterceptDefectsTests
{
    private const int Win = KeyIntercept.VkLWin, Alt = KeyIntercept.VkLMenu, Tab = KeyIntercept.VkTab, Shift = KeyIntercept.VkLShift;
    private long _t;
    private InterceptResult K(KeyIntercept k, int vk, bool down, bool? alt = null, int dt = 10) { _t += dt; return k.OnKey(vk, down, false, _t, alt); }

    [Fact]
    public void Double_Win_Second_Tap_Is_Also_Intercepted_With_Mask()
    {
        var k = new KeyIntercept();
        K(k, Win, true); Assert.Equal(InterceptAction.OpenStart, K(k, Win, false).Action);
        K(k, Win, true, null, 300);
        var u = K(k, Win, false);
        Assert.Equal(InterceptAction.OpenStart, u.Action); // второй Win закрывает наш Start (App переключает окно)
        Assert.True(u.InjectMask);                        // и Windows не открывает свой «Пуск»
        Assert.False(u.Swallow);
    }

    [Fact]
    public void Tab_Many_Times_With_Own_Window_In_Front_Keeps_Stepping_And_Commit_Arrives()
    {
        var k = new KeyIntercept();
        K(k, Alt, true);
        Assert.Equal(InterceptAction.OpenSwitcher, K(k, Tab, true, true).Action);
        K(k, Tab, false, true);
        for (int i = 0; i < 6; i++)
        {
            var r = K(k, Tab, true, true);
            Assert.True(r.Swallow); Assert.Equal(InterceptAction.SwitcherNext, r.Action);
            Assert.True(K(k, Tab, false, true).Swallow);
        }
        K(k, Shift, true, true);
        Assert.Equal(InterceptAction.SwitcherPrev, K(k, Tab, true, true).Action);
        K(k, Tab, false, true); K(k, Shift, false, true);
        Assert.Equal(InterceptAction.SwitcherCommit, K(k, Alt, false, false).Action);
    }

    [Fact]
    public void Lost_Alt_Up_Is_Detected_By_Event_Flag_And_Switcher_Cancelled()
    {
        var k = new KeyIntercept();
        K(k, Alt, true); K(k, Tab, true, true); K(k, Tab, false, true);
        // Alt-up потерян: следующая клавиша приходит уже без флага Alt
        var r = K(k, 0x41, true, false);
        Assert.Equal(InterceptAction.SwitcherCancel, r.Action);
        Assert.False(r.Swallow);
        Assert.False(k.SwitcherOpen);
        Assert.False(k.ModifierHeld);
    }

    [Fact]
    public void Alt_Flag_Without_Our_State_Starts_Alt_Tab_When_Hook_Installed_Late()
    {
        var k = new KeyIntercept();
        Assert.Equal(InterceptAction.OpenSwitcher, K(k, Tab, true, true).Action);
    }

    [Fact]
    public void Plain_Tab_Without_Flag_Is_Not_Intercepted()
    {
        var k = new KeyIntercept();
        Assert.Equal(InterceptResult.Pass, K(k, Tab, true, false));
    }

    [Fact]
    public void Stuck_Win_Is_Forgotten_After_Silence()
    {
        var k = new KeyIntercept();
        K(k, Win, true);                 // Win-up потерян
        K(k, Win, true, null, KeyIntercept.StuckMs + 10); // новое нажатие через время — свежее
        Assert.Equal(InterceptAction.OpenStart, K(k, Win, false).Action);
    }

    [Fact]
    public void Win_Auto_Repeat_Within_Silence_Limit_Stays_A_Hold()
    {
        var k = new KeyIntercept();
        K(k, Win, true);
        for (int i = 0; i < 5; i++) K(k, Win, true, null, 30);
        Assert.Equal(InterceptResult.Pass, K(k, Win, false));
    }

    [Fact]
    public void ModifierHeld_Tracks_Win_And_Alt()
    {
        var k = new KeyIntercept();
        Assert.False(k.ModifierHeld);
        K(k, Win, true); Assert.True(k.ModifierHeld);
        K(k, Win, false); Assert.False(k.ModifierHeld);
        K(k, Alt, true); Assert.True(k.ModifierHeld);
        K(k, Alt, false); Assert.False(k.ModifierHeld);
    }
}

public class LockKeysRawInputTests
{
    [Fact]
    public void Raw_Input_Is_Off_While_Hook_Feeds_And_Returns_After()
    {
        int reg = 0, unreg = 0;
        var s = new DynamicIsland.Services.LockKeysService(System.Windows.Threading.Dispatcher.CurrentDispatcher, _ => { reg++; return true; }, () => unreg++);
        s.SetEnabled(true);
        Assert.Equal((1, 0), (reg, unreg));
        s.SetHookFeeds(true);                    // хук встал: Raw Input снят, иначе хук молчит при своём окне спереди
        Assert.Equal((1, 1), (reg, unreg));
        s.SetHookFeeds(false);                   // хук снят: Raw Input вернулся
        Assert.Equal((2, 1), (reg, unreg));
        s.Dispose();
        Assert.Equal((2, 2), (reg, unreg));
    }

    [Fact]
    public void Hook_First_Then_Enable_Never_Registers_Raw_Input()
    {
        int reg = 0;
        var s = new DynamicIsland.Services.LockKeysService(System.Windows.Threading.Dispatcher.CurrentDispatcher, _ => { reg++; return true; }, () => { });
        s.SetHookFeeds(true);
        s.SetEnabled(true);
        Assert.Equal(0, reg);
        s.SetEnabled(false);
        s.SetHookFeeds(false);                   // индикатор выключен — подписки нет и после снятия хука
        Assert.Equal(0, reg);
    }
}

public class KeyInterceptPolicyTests
{
    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(false, false, false, false)]   // выключатель
    [InlineData(true, true, false, false)]     // пилюля скрыта
    [InlineData(true, false, true, false)]     // игровая сессия
    public void WantHook(bool enabled, bool hidden, bool game, bool expected) =>
        Assert.Equal(expected, KeyInterceptPolicy.WantHook(enabled, hidden, game));

    [Theory]
    [InlineData(InterceptAction.OpenStart, false, true)]
    [InlineData(InterceptAction.OpenSwitcher, false, true)]
    [InlineData(InterceptAction.OpenStart, true, false)]       // игра спереди: обычный Win
    [InlineData(InterceptAction.OpenSwitcher, true, false)]    // игра спереди: обычный Alt+Tab
    [InlineData(InterceptAction.None, true, true)]
    [InlineData(InterceptAction.SwitcherCommit, true, true)]   // закрытие уже открытого не блокируем
    [InlineData(InterceptAction.SwitcherCancel, true, true)]
    public void AllowAction(InterceptAction a, bool fs, bool expected) =>
        Assert.Equal(expected, KeyInterceptPolicy.AllowAction(a, fs));

    [Theory]
    [InlineData(InterceptAction.OpenStart, false, true, false)]       // диспетчер задач от администратора спереди: обычный Win (TV-147)
    [InlineData(InterceptAction.OpenSwitcher, false, true, false)]    // и обычный Alt+Tab
    [InlineData(InterceptAction.OpenStart, false, false, true)]
    [InlineData(InterceptAction.SwitcherCommit, false, true, true)]   // закрытие уже открытого не блокируем
    public void AllowAction_Blocks_When_Foreground_Has_Higher_Rights(InterceptAction a, bool fs, bool higher, bool expected) =>
        Assert.Equal(expected, KeyInterceptPolicy.AllowAction(a, fs, higher));
}

public class KeyInterceptWiringTests
{
    [Theory]
    [InlineData(0x3000, 0x2000, true)]            // диспетчер задач (High) при нашем Medium
    [InlineData(0x2000, 0x2000, false)]
    [InlineData(0x1000, 0x2000, false)]
    [InlineData(0x2000, 0x3000, false)]           // мы сами от администратора
    [InlineData(0x3000, 0x3000, false)]           // окно High без повышения при нашем High — не выше
    [InlineData(int.MaxValue, 0x2000, true)]      // не удалось узнать — считаем выше
    public void IntegrityRule_Higher_Only_When_Foreground_Is_Above_Us(int fg, int self, bool expected) =>
        Assert.Equal(expected, DynamicIsland.Interop.IntegrityRule.IsHigher(fg, self));

    [Fact]
    public void IntegrityOf_Reads_Own_Level_And_Unknown_Pid_Is_Higher()
    {
        int own = DynamicIsland.Interop.ForegroundElevation.IntegrityOf((uint)Environment.ProcessId);
        Assert.InRange(own, 0x1000, 0x4000);                                                       // настоящее RID (Medium/High), а не «не знаем»
        Assert.Equal(int.MaxValue, DynamicIsland.Interop.ForegroundElevation.IntegrityOf(0xFFFFFFF0)); // нет такого процесса
    }

    [Theory]
    [InlineData(@"C:\Windows\SystemApps\Microsoft.Windows.StartMenuExperienceHost_cw5n1h2txyewy\StartMenuExperienceHost.exe", true)]
    [InlineData(@"C:\Windows\SystemApps\MicrosoftWindows.Client.CBS_cw5n1h2txyewy\SearchHost.exe", true)]
    [InlineData(@"C:\WINDOWS\SystemApps\ShellExperienceHost_cw5n1h2txyewy\shellexperiencehost.EXE", true)]
    [InlineData(@"C:\Windows\System32\Taskmgr.exe", false)]      // диспетчер задач — не меню «Пуск»
    [InlineData(@"C:\x\NotSearchHost.exe", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsStartHostExe(string? path, bool expected) => Assert.Equal(expected, KeyInterceptPolicy.IsStartHostExe(path));

    [Fact]
    public void Second_Win_Over_Windows_Start_Takes_Rights_From_Window_Underneath()
    {
        var svc = Src("Services/KeyInterceptService.cs");
        // на смене переднего окна запоминаем «настоящее» окно (не меню Windows)
        Assert.Contains("if (fgPid != 0 && fgPid != Environment.ProcessId && !ForegroundElevation.IsStartHost(fgPid)) _lastRealPid = fgPid;", svc);
        var it = Src("Interop/IdleTime.cs");
        // спереди меню «Пуск» Windows — права берём у запомненного окна под ним (диспетчер задач от админа → не перехватываем второй Win)
        Assert.Contains("if (lastRealPid > 0 && lastRealPid != Environment.ProcessId && IsStartHost(pid)) pid = lastRealPid;", it);
    }

    [Fact]
    public void Service_Checks_Foreground_Rights_Only_On_First_Win_Alt()
    {
        var svc = Src("Services/KeyInterceptService.cs");
        Assert.Contains("_higherAtDown = HigherSafe(_lastRealPid);", svc);
        Assert.Equal(2, svc.Split("HigherSafe(").Length - 1); // объявление и один вызов на первом Win/Alt
    }

    private static string Src(string rel, [CallerFilePath] string here = "") => File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", rel))).Replace("\r\n", "\n");

    [Fact]
    public void Key_Codes_Are_Never_Logged_Or_Stored()
    {
        foreach (var f in new[] { "Core/KeyIntercept.cs", "Services/KeyInterceptService.cs" })
        {
            var s = Src(f);
            // в журнал — только фиксированные строки/имя типа исключения, без кода клавиши
            foreach (var line in s.Split('\n'))
            {
                if (!line.Contains("Log.Write(")) continue;
                Assert.DoesNotContain("vk", line, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("vkCode", line);
                Assert.DoesNotContain("wParam", line);
                Assert.DoesNotContain("lParam", line);
            }
            Assert.DoesNotContain("File.", s);
            Assert.DoesNotContain("StreamWriter", s);
            Assert.DoesNotContain("Clipboard", s);
            Assert.DoesNotContain("MapVirtualKey", s);   // символы не получаем
            Assert.DoesNotContain("ToUnicode", s);
            Assert.DoesNotContain("GetKeyboardState", s);
        }
    }

    [Fact]
    public void Hook_Is_Low_Level_Keyboard_Only_On_Its_Own_Thread_Without_Timers()
    {
        var svc = Src("Services/KeyInterceptService.cs");
        Assert.Contains("WH_KEYBOARD_LL = 13", svc);
        Assert.Equal(1, svc.Split("SetWindowsHookEx(WH_KEYBOARD_LL").Length - 1);
        Assert.DoesNotContain("WH_MOUSE", svc);
        Assert.DoesNotContain("new Timer", svc);
        Assert.DoesNotContain("DispatcherTimer", svc);
        Assert.Contains("new Thread(", svc);
        Assert.Contains("UnhookWindowsHookEx(_kb)", svc);
        Assert.Contains("if (r.Action is InterceptAction.OpenStart or InterceptAction.OpenSwitcher && !KeyInterceptPolicy.AllowAction(r.Action, _fsAtDown, _higherAtDown))", svc); // в игре — обычные Win/Alt+Tab; решение — по состоянию на нажатии Win/Alt
        Assert.Contains("if (first) { _fsAtDown = IsFullscreenSafe(); _higherAtDown = HigherSafe(_lastRealPid); }", svc); // проба и проверка прав только на первом Win/Alt
        Assert.Contains("modKey ? IsPhysicallyDown : null", svc); // сверка остальных клавиш по железу — только на Win/Alt-down; саму клавишу события Resync пропускает
        Assert.Contains("LLKHF_ALTDOWN", svc);
        // о каждой постановке и каждом снятии хука (игра, конец потока) узнаёт индикатор Caps/Num, иначе он остался бы без источника
        Assert.Equal(1, svc.Split("RaiseHook(true);").Length - 1);
        Assert.Equal(2, svc.Split("_kb = IntPtr.Zero; RaiseHook(false);").Length - 1);
        Assert.Equal(2, svc.Split("UnhookWindowsHookEx(_kb)").Length - 1);
        Assert.Contains("bool fs = fgPid != Environment.ProcessId && IsFullscreenSafe();", svc); // свои окна не меняют состояние хука
        // IsFullscreenSafe() (Probe) зовётся лишь из Reevaluate и на Open*, не на каждой клавише
        Assert.Equal(3, svc.Split("IsFullscreenSafe()").Length - 1); // объявление, Reevaluate и первый Win/Alt
        Assert.Contains("if (fs && _kb != IntPtr.Zero)", svc); // в игре клавиатурный хук снимается совсем
        Assert.Contains("else if (!fs && _kb == IntPtr.Zero)", svc); // и возвращается, когда игра ушла
        Assert.Contains("private bool Reevaluate()", svc);
        Assert.Contains("if (_startFailed) { _thread = null; _threadId = 0; }", svc); // не встал хук — Active не врёт // на смене переднего окна хук снимается/ставится
        // в колбэке нет блокирующих вызовов в UI-поток
        Assert.DoesNotContain("Dispatcher.Invoke(", svc);
        Assert.DoesNotContain(".Wait(", svc.Replace("ready.Wait(2000)", ""));
    }

    [Fact]
    public void Swallowing_Is_Never_Done_On_Failure()
    {
        var svc = Src("Services/KeyInterceptService.cs");
        var catchPart = svc[svc.IndexOf("catch (Exception ex)\n        {\n            Log.Write($\"key intercept callback", StringComparison.Ordinal)..];
        Assert.Contains("CallNextHookEx", catchPart.Substring(0, Math.Min(catchPart.Length, 400)));
    }

    [Fact]
    public void App_Wires_Intercept_By_Visibility_And_Game()
    {
        var app = Src("App.xaml.cs");
        Assert.Contains("WireIntercept();", app);
        Assert.Contains("KeyInterceptPolicy.WantHook(Settings.InterceptWinTabEnabled, _island == null || _island.IsHiddenForIntercept, Session.Active)", app);
        Assert.Contains("FullscreenState.Probe(pill, Settings.ShowOverBrowserFullscreen).Hide", app); // игры снимают хук независимо от «тишины в полноэкранном»
        Assert.Contains("_island.HiddenStateChanged += UpdateIntercept;", app);
        Assert.Contains("Intercept?.Dispose();", app);
        Assert.Contains("_lockKeys?.SetHookFeeds(on)", app);
        Assert.Contains("_lockKeys.SetHookFeeds(_hookOn)", app);
        Assert.Contains("_lockKeys?.FeedKey(vk, isBreak)", app);
        Assert.Contains("case InterceptAction.OpenStart: StartRequested?.Invoke();", app);
        Assert.Contains("case InterceptAction.OpenSwitcher: SwitcherRequested?.Invoke();", app);
        var isl = Src("UI/IslandWindow.xaml.cs");
        Assert.Contains("public bool IsHiddenForIntercept => _userHidden || _autoHidden;", isl);
    }

    [Fact]
    public void Enabled_By_Default()
    {
        Assert.True(new AppSettings().InterceptWinTabEnabled);
    }

    [Fact]
    public void Notes_For_Settings_Exist()
    {
        Assert.Contains("администратора", DynamicIsland.Services.KeyInterceptService.UipiNote);
        Assert.Contains("не читаются", DynamicIsland.Services.KeyInterceptService.PrivacyNote);
    }
}
