using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using DynamicIsland.Core;
using DynamicIsland.Interop;

namespace DynamicIsland.UI;

/// <summary>
/// TV-85: оверлей выделения области на весь виртуальный экран (по образцу пипетки). Тянем рамку мышью; отпустили —
/// оверлей закрывается и отдаёт прямоугольник в физических пикселях. Esc, правая кнопка, потеря фокуса, щелчок без
/// протягивания — отмена. Перерисовка только по движению мыши, без таймеров.
/// </summary>
internal sealed class ScreenTextOverlay : Window
{
    internal const byte DimAlpha = 0x59;

    private readonly Action<(int X, int Y, int Width, int Height)?> _done;
    private readonly Canvas _canvas = new();
    private readonly System.Windows.Shapes.Path _dim = new() { IsHitTestVisible = false };
    private readonly Border _frame;
    private readonly Border _hint;
    private Point? _from;
    private bool _finished;
    private bool _closing;

    public ScreenTextOverlay(Action<(int X, int Y, int Width, int Height)?> done)
    {
        _done = done;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)); // 1/255: мышь ловим, экран не меняем
        Cursor = Cursors.Cross;
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        // Рамка рисуется снаружи выделенного: если исключение из захвата не сработало, она в кадр всё равно не попадёт
        _frame = new Border { BorderBrush = new SolidColorBrush(Color.FromRgb(0x2E, 0x90, 0xFF)), BorderThickness = new Thickness(2), IsHitTestVisible = false, Visibility = Visibility.Hidden };
        _hint = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xEB, 0, 0, 0)),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 8, 14, 8),
            IsHitTestVisible = false,
            Child = new TextBlock { Text = "Выделите текст мышью · Esc — отмена", Foreground = Brushes.White, FontFamily = new FontFamily("Segoe UI"), FontSize = 13 },
        };
        _canvas.Children.Add(_dim);
        _canvas.Children.Add(_frame);
        _canvas.Children.Add(_hint);
        Content = _canvas;

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            // Затемняем только если оверлей исключён из захвата — иначе затемнение попало бы в распознаваемый кадр
            if (Native.ExcludeFromCapture(hwnd)) _dim.Fill = new SolidColorBrush(Color.FromArgb(DimAlpha, 0, 0, 0));
            else Log.Write("screentext: exclude from capture failed");
        };
        Loaded += (_, _) => { Dim(null); PlaceHint(); };
        MouseLeftButtonDown += (_, e) => { e.Handled = true; _from = e.GetPosition(_canvas); _hint.Visibility = Visibility.Hidden; CaptureMouse(); };
        MouseMove += (_, e) => { if (_from is Point a) Draw(new Rect(a, e.GetPosition(_canvas))); };
        MouseLeftButtonUp += (_, e) => { e.Handled = true; if (_from != null) Finish(e.GetPosition(_canvas)); };
        MouseRightButtonUp += (_, e) => { e.Handled = true; Finish(null); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Finish(null); } };
        Deactivated += (_, _) => Finish(null);
    }

    /// <summary>Нарисовать рамку выделения (в координатах окна).</summary>
    internal void Draw(Rect r)
    {
        var outer = Rect.Inflate(r, _frame.BorderThickness.Left, _frame.BorderThickness.Top);
        Canvas.SetLeft(_frame, outer.X);
        Canvas.SetTop(_frame, outer.Y);
        _frame.Width = outer.Width;
        _frame.Height = outer.Height;
        _frame.Visibility = Visibility.Visible;
        Dim(r);
    }

    private void Dim(Rect? hole)
    {
        Geometry all = new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight));
        _dim.Data = hole is Rect h ? new CombinedGeometry(GeometryCombineMode.Exclude, all, new RectangleGeometry(h)) : all;
    }

    /// <summary>Подсказка — по центру сверху основного монитора, под пилюлей.</summary>
    private void PlaceHint()
    {
        _hint.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(_hint, -SystemParameters.VirtualScreenLeft + (SystemParameters.PrimaryScreenWidth - _hint.DesiredSize.Width) / 2);
        Canvas.SetTop(_hint, -SystemParameters.VirtualScreenTop + 80);
    }

    /// <summary>Один раз: закрыть и отдать область (to == null — отмена).</summary>
    private void Finish(Point? to)
    {
        if (_finished) return;
        _finished = true;
        (int, int, int, int)? area = null;
        try
        {
            if (_from is Point a && to is Point b)
            {
                Point p = _canvas.PointToScreen(a), q = _canvas.PointToScreen(b); // физические пиксели экрана
                area = ScreenTextView.Area(p.X, p.Y, q.X, q.Y);
            }
        }
        catch (Exception ex) { Log.Write($"screentext area failed: {ex.GetType().Name}"); }
        ReleaseMouseCapture();
        if (!_closing) Close();
        _done(area);
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        _closing = true;
        base.OnClosing(e);
        Finish(null);
    }
}
