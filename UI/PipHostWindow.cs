using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using DynamicIsland.Core;
using DynamicIsland.Interop;

namespace DynamicIsland.UI;

/// <summary>
/// Окно-хост живой миниатюры PiP под пилюлей (TV-30ui): без рамки, без прозрачности WPF, поверх всех, без фокуса.
/// Видео рисует DWM (PipThumbnail), мы только держим прямоугольник и рамку цвета пилюли.
/// Создаётся, когда PiP появился, и закрывается после затухания, когда он исчез. Свой таймер — только на ~200 мс затухания.
/// </summary>
internal sealed class PipHostWindow : Window
{
    private const int FadeSteps = 12;
    private const int WS_EX_LAYERED = 0x00080000, GWL_EXSTYLE = -20, LWA_ALPHA = 0x2;

    private readonly PipThumbnail _thumb = new();
    private readonly DispatcherTimer _fade = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Action _onShow, _onReturn;
    private readonly Action<bool>? _onHover;
    private readonly Button _showBtn, _returnBtn;
    private IntPtr _hwnd;
    private int _step;
    private bool _fadeIn;
    private bool _closing;
    private PxRect _thumbRect;

    public PipHostWindow(Action onShow, Action onReturn, Action<bool>? onHover = null)
    {
        _onShow = onShow;
        _onReturn = onReturn;
        _onHover = onHover;
        // Миниатюра лежит поверх раскрытой пилюли (хаб): наведение на неё не должно сворачивать пилюлю
        MouseEnter += (_, _) => _onHover?.Invoke(true);
        MouseLeave += (_, _) => _onHover?.Invoke(false);
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = false;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Cursor = Cursors.Hand;
        Focusable = false;
        Title = "Dynamic Island PiP";
        MouseLeftButtonUp += (_, e) => { if (e.OriginalSource is not DependencyObject d || !IsInButton(d)) Run(_onShow, "show"); };
        _showBtn = MakeButton("", "Показать PiP", "PipShowButton", () => Run(_onShow, "show"));
        _returnBtn = MakeButton("", "Вернуть видео во вкладку", "PipReturnButton", () => Run(_onReturn, "return"));
        var strip = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom, Height = PipLayout.StripDip, Margin = new Thickness(0, 0, 0, 2),
        };
        strip.Children.Add(_showBtn);
        strip.Children.Add(_returnBtn);
        Content = strip;
        _fade.Tick += OnFadeTick;
    }

    private static bool IsInButton(DependencyObject d)
    {
        while (d != null) { if (d is Button) return true; d = VisualTreeHelper.GetParent(d); }
        return false;
    }

    private static void Run(Action a, string what)
    {
        try { a(); } catch (Exception ex) { Log.Write($"pip {what} failed: {ex.Message}"); }
    }

    private Button MakeButton(string glyph, string tip, string id, Action click)
    {
        var b = new Button
        {
            Content = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 14,
            Width = 34, Height = 26, Margin = new Thickness(4, 0, 4, 0), Padding = new Thickness(0),
            BorderThickness = new Thickness(0), Background = Brushes.Transparent, Cursor = Cursors.Hand,
            Focusable = false, ToolTip = tip,
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(b, id);
        System.Windows.Automation.AutomationProperties.SetName(b, tip);
        b.Click += (_, _) => click();
        return b;
    }

    public bool IsClosing => _closing;
    public bool ThumbLive => _thumb.IsLive;

    /// <summary>Создаёт HWND без показа (нужен для Register до первого кадра).</summary>
    public IntPtr EnsureHandle()
    {
        if (_hwnd == IntPtr.Zero)
        {
            _hwnd = new WindowInteropHelper(this).EnsureHandle();
            Native.MakeToolWindowNoActivate(_hwnd);
            long ex = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64() | WS_EX_LAYERED;
            SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr(ex));
            SetLayeredWindowAttributes(_hwnd, 0, 0, LWA_ALPHA); // начинаем с полной прозрачности — потом проявляем
            PipThumbnail.RoundCorners(_hwnd);
        }
        return _hwnd;
    }

    /// <summary>Привязать источник; false — не вышло (окно закрылось).</summary>
    public bool Attach(IntPtr source)
    {
        EnsureHandle();
        return _thumb.Register(_hwnd, source);
    }

    public bool TryGetSourceSize(out int w, out int h) => _thumb.TryGetSourceSize(out w, out h);

    /// <summary>Положение хоста (пиксели экрана) и прямоугольник видео внутри него; цвет рамки — от пилюли.</summary>
    public void Layout(PxRect host, PxRect thumb, Brush background)
    {
        EnsureHandle();
        Background = background;
        var c = background is SolidColorBrush sb ? sb.Color : Colors.Black;
        bool darkPill = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) < 140;
        var fg = darkPill ? Brushes.White : Brushes.Black;
        _showBtn.Foreground = fg;
        _returnBtn.Foreground = fg;
        _thumbRect = thumb;
        SetWindowPos(_hwnd, new IntPtr(-1) /* HWND_TOPMOST */, host.X, host.Y, host.W, host.H, 0x0010 /* NOACTIVATE */);
        _thumb.Update(thumb.X, thumb.Y, thumb.W, thumb.H, true);
    }

    public void Appear()
    {
        _closing = false;
        EnsureHandle();
        if (!IsVisible) Show();
        StartFade(true);
    }

    /// <summary>Затухание и закрытие. Миниатюру отвязываем сразу: источника уже нет.</summary>
    public void Disappear()
    {
        if (_closing) return;
        _closing = true;
        _thumb.Unregister();
        if (!IsVisible) { Close(); return; }
        StartFade(false);
    }

    private void StartFade(bool fadeIn)
    {
        _fadeIn = fadeIn;
        _step = 0;
        _fade.Start();
        OnFadeTick(null, EventArgs.Empty);
    }

    private void OnFadeTick(object? s, EventArgs e)
    {
        _step++;
        SetLayeredWindowAttributes(_hwnd, 0, PipLayout.FadeAlpha(_step, FadeSteps, _fadeIn), LWA_ALPHA);
        if (_step < FadeSteps) return;
        _fade.Stop();
        if (!_fadeIn) Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        _fade.Stop();
        _thumb.Dispose();
        base.OnClosed(e);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
