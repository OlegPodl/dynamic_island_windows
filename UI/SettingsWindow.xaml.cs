using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DynamicIsland.Core;
using DynamicIsland.Services;

namespace DynamicIsland.UI;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly Action _apply;
    private readonly bool _ready;

    public SettingsWindow(AppSettings settings, Action apply)
    {
        InitializeComponent();
        _settings = settings;
        _apply = apply;

        OpacitySlider.Value = settings.Opacity;
        TopSlider.Value = settings.TopOffset;
        DurationSlider.Value = settings.NotificationSeconds;
        AutoStartBox.IsChecked = settings.AutoStart;
        SystemNotifBox.IsChecked = settings.ShowSystemNotifications;
        BuildColorSwatches();
        ColorBox.Text = settings.TextColor;

        _ready = true;
        UpdateLabels();
    }

    private void Slider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready) return;
        _settings.Opacity = Math.Round(OpacitySlider.Value, 2);
        _settings.TopOffset = Math.Round(TopSlider.Value);
        _settings.NotificationSeconds = (int)Math.Round(DurationSlider.Value);
        UpdateLabels();
        _apply(); // применяем сразу, сохраняем при закрытии окна
    }

    private void AutoStart_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.AutoStart = AutoStartBox.IsChecked == true;
        AutoStartService.Sync(_settings.AutoStart);
    }

    private static readonly string[] Presets =
    {
        "#FFFFFF", "#D9D9D9", "#FFD60A", "#FF9F0A", "#FF6B6B", "#FF8FD8", "#BF8CFF", "#64D2FF", "#5EEAD4", "#7CFC8A",
    };

    private void BuildColorSwatches()
    {
        foreach (var hex in Presets)
        {
            var swatch = new Button
            {
                Width = 26,
                Height = 26,
                Margin = new Thickness(0, 0, 6, 6),
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0, 0, 0)),
                ToolTip = hex,
                Cursor = System.Windows.Input.Cursors.Hand,
            };
            swatch.Click += (_, _) => ColorBox.Text = hex; // TextChanged применит цвет
            ColorPanel.Children.Add(swatch);
        }
    }

    private void ColorBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var text = ColorBox.Text.Trim();
        Color color;
        try
        {
            color = (Color)ColorConverter.ConvertFromString(text.StartsWith('#') ? text : "#" + text);
        }
        catch
        {
            return; // пока не дописан — ничего не меняем
        }
        ColorPreview.Background = new SolidColorBrush(color);
        if (!_ready) return;
        _settings.TextColor = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        _apply();
    }

    private void SystemNotif_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.ShowSystemNotifications = SystemNotifBox.IsChecked == true;
    }

    private void Test_Click(object sender, RoutedEventArgs e) =>
        ((App)Application.Current).ShowTestNotification();

    private void UpdateLabels()
    {
        OpacityLabel.Text = $"Непрозрачность фона: {Math.Round(_settings.Opacity * 100)}%";
        TopLabel.Text = $"Отступ сверху: {_settings.TopOffset} px";
        DurationLabel.Text = $"Показ уведомления: {_settings.NotificationSeconds} сек";
    }
}
