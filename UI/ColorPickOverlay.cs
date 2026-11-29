using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using DynamicIsland.Core;
using DynamicIsland.Interop;
using DynamicIsland.Services;

namespace DynamicIsland.UI;

/// <summary>
/// TV-68ui: оверлей пипетки на весь виртуальный экран. Исключён из захвата экрана (тогда слегка затемняет), иначе почти прозрачный (1/255);
/// так GetPixel видит то, что под ним, а не оверлей. Образец с HEX — рядом с курсором, не под ним.
/// Превью — по MouseMove (без таймеров). Клик — копировать и закрыть; Esc, правая кнопка, потеря фокуса — отмена.
/// </summary>
internal sealed class ColorPickOverlay : Window
{
    /// <summary>Лёгкое затемнение экрана в режиме пипетки — только когда оверлей исключён из захвата.</summary>
    internal const byte DimAlpha = 0x26;

    private readonly Action<PickedColor?> _done;
    private readonly Canvas _canvas = new();
    private readonly Border _label;
    private readonly Border _swatch;
    private readonly TextBlock _hex;
    private bool _finished;
    private bool _closing; // закрывают снаружи (выход из пилюли): второй Close() во время закрытия бросает

    public ColorPickOverlay(Action<PickedColor?> done)
    {
        _done = done;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)); // 1/255: мышь ловим, цвет экрана не меняем
        Cursor = Cursors.Cross;
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        _swatch = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(6), BorderBrush = Brushes.White, BorderThickness = new Thickness(1) };
        _hex = new TextBlock { FontFamily = new FontFamily("Segoe UI"), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White,
                               Margin = new Thickness(8, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center, Text = "…" };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_swatch);
        row.Children.Add(_hex);
        _label = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xEB, 0, 0, 0)),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(8, 6, 10, 6),
            Child = row,
            IsHitTestVisible = false,
            Visibility = Visibility.Hidden,
        };
        _canvas.Children.Add(_label);
        Content = _canvas;

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            // Замер 2026-11-29 (scratchpad pixtest.ps1, белый фон): оверлей 1/255 без исключения — GetPixel #FEFEFE;
            // с исключением даже 50% затемнение — #FFFFFF. Поэтому затемняем, только если исключение сработало.
            if (Native.ExcludeFromCapture(hwnd)) Background = new SolidColorBrush(Color.FromArgb(DimAlpha, 0, 0, 0));
            else Log.Write("colorpick: exclude from capture failed");
        };
        MouseMove += OnMove;
        MouseLeftButtonUp += (_, e) => { e.Handled = true; Finish(pick: true); };
        MouseRightButtonUp += (_, e) => { e.Handled = true; Finish(pick: false); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Finish(pick: false); } };
        Deactivated += (_, _) => Finish(pick: false);
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        try
        {
            var p = e.GetPosition(_canvas);
            if (ColorPickerService.Peek() is PickedColor c)
            {
                _swatch.Background = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
                _hex.Text = c.Hex;
            }
            _label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var sz = _label.DesiredSize;
            var (x, y) = PickerLayout.LabelAt(p.X, p.Y, sz.Width, sz.Height, ActualWidth, ActualHeight);
            Canvas.SetLeft(_label, x);
            Canvas.SetTop(_label, y);
            _label.Visibility = Visibility.Visible;
        }
        catch (Exception ex) { Log.Write($"colorpick move failed: {ex.GetType().Name}"); }
    }

    /// <summary>Один раз: снять цвет (если клик) и закрыть. Цвет снимаем до закрытия — курсор ещё на месте.</summary>
    private void Finish(bool pick)
    {
        if (_finished) return;
        _finished = true;
        PickedColor? result = null;
        try { if (pick) result = PickNow(); }
        catch (Exception ex) { Log.Write($"colorpick failed: {ex.GetType().Name}"); }
        if (!_closing) Close();
        _done(result);
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        _closing = true;
        base.OnClosing(e);
        Finish(pick: false); // закрыли не кликом/Esc — это отмена
    }

    /// <summary>Кто копирует в буфер — решает владелец (окно пилюли), его hwnd задаёт PickHwnd.</summary>
    public IntPtr PickHwnd { get; init; }

    private PickedColor? PickNow() => ColorPickerService.PickToClipboard(PickHwnd);
}
