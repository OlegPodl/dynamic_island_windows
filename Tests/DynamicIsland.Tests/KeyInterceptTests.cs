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
}

public class KeyInterceptWiringTests
{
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
        Assert.Contains("if (r.Action is InterceptAction.OpenStart or InterceptAction.OpenSwitcher && !KeyInterceptPolicy.AllowAction(r.Action, IsFullscreenSafe()))", svc); // в игре — обычные Win/Alt+Tab, проба только на Open*
        // IsFullscreenSafe() (Probe) зовётся лишь из Reevaluate и на Open*, не на каждой клавише
        Assert.Equal(3, svc.Split("IsFullscreenSafe()").Length - 1); // объявление, Reevaluate и одно условие на Open*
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
