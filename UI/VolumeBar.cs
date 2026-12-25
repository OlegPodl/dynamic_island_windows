using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DynamicIsland.UI;

/// <summary>
/// Ползунок громкости приложения: кнопка «без звука» и дорожка. Без таймеров и анимаций.
/// Клик/перетаскивание по дорожке задаёт громкость; события наружу — только от действий пользователя.
/// </summary>
internal sealed class VolumeBar : Grid
{
    private readonly Button _mute;
    private readonly TextBlock _glyph;
    private readonly Grid _track;
    private readonly Border _fill;
    private bool _dragging;
    private double _value;
    private bool _muted;

    /// <summary>Пользователь задал громкость 0..1.</summary>
    public event Action<float>? VolumeChosen;
    /// <summary>Пользователь нажал «без звука».</summary>
    public event Action? MuteToggled;

    public VolumeBar(Style buttonStyle, string automationPrefix)
    {
        Height = 24;
        Background = Brushes.Transparent;
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _glyph = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets") };
        _mute = new Button { Style = buttonStyle, Width = 26, Height = 24, FontSize = 13, Content = _glyph, ToolTip = "Без звука" };
        AutomationProperties.SetAutomationId(_mute, automationPrefix + "MuteButton");
        AutomationProperties.SetName(_mute, "Без звука");
        _mute.Click += (_, _) => MuteToggled?.Invoke();
        Children.Add(_mute);

        _track = new Grid { Height = 18, Background = Brushes.Transparent, Cursor = Cursors.Hand, Margin = new Thickness(4, 0, 6, 0) };
        SetColumn(_track, 1);
        AutomationProperties.SetAutomationId(_track, automationPrefix + "Slider");
        AutomationProperties.SetName(_track, "Громкость приложения");
        var rail = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)), VerticalAlignment = VerticalAlignment.Center };
        _fill = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Width = 0 };
        _track.Children.Add(rail);
        _track.Children.Add(_fill);
        _track.SizeChanged += (_, _) => Render();
        _track.MouseLeftButtonDown += OnDown;
        _track.MouseMove += OnMove;
        _track.MouseLeftButtonUp += OnUp;
        _track.LostMouseCapture += (_, _) => _dragging = false;
        Children.Add(_track);
    }

    /// <summary>Цвет заполненной части: акцент пилюли (от обложки или цвет темы).</summary>
    public void SetAccent(Brush accent) => _fill.Background = accent;

    /// <summary>Показать значение из системы. Пока пользователь тянет ползунок, внешние обновления не двигают его.</summary>
    public void SetState(double volume, bool muted)
    {
        if (_dragging) return;
        _value = Math.Clamp(volume, 0, 1);
        _muted = muted;
        _glyph.Text = muted || _value <= 0 ? "" : _value < 0.34 ? "" : _value < 0.67 ? "" : "";
        _fill.Opacity = muted ? 0.4 : 1;
        Render();
    }

    private void Render() => _fill.Width = Math.Max(0, _value * _track.ActualWidth);

    private double At(MouseEventArgs e)
    {
        double w = _track.ActualWidth;
        return w <= 0 ? 0 : Math.Clamp(e.GetPosition(_track).X / w, 0, 1);
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        _dragging = true;
        _track.CaptureMouse();
        Apply(At(e));
        e.Handled = true;
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (_dragging) Apply(At(e));
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        Apply(At(e));
        _dragging = false;
        _track.ReleaseMouseCapture();
        e.Handled = true; // клик по ползунку не должен открывать плеер и не должен долетать до пилюли
    }

    private void Apply(double v)
    {
        _value = v;
        Render();
        VolumeChosen?.Invoke((float)v);
    }
}
