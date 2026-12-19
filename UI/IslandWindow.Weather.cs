using System;
using System.Windows;
using DynamicIsland.Core;
using DynamicIsland.Services;

namespace DynamicIsland.UI;

// погода. В свёрнутой пилюле справа от часов «☁ +12°» (в медиа-виде не показываем), в хабе — в плитке часов.
// Обновляемся только по событию сервиса (оно уже в UI-потоке), без своих таймеров. Пока погода видна, свёрнутая пилюля шире.
public partial class IslandWindow
{
    private WeatherService? _weather;
    private bool _weatherShown;

    internal void AttachWeather(WeatherService weather)
    {
        _weather = weather;
        weather.Updated += OnWeatherUpdated;
        ApplyWeather(weather.Current);
    }

    private void DetachWeather()
    {
        if (_weather != null) _weather.Updated -= OnWeatherUpdated;
        _weather = null;
    }

    private void OnWeatherUpdated(WeatherNow? w)
    {
        try { ApplyWeather(w); }
        catch (Exception ex) { Log.Write($"weather ui failed: {ex.GetType().Name}"); }
    }

    private void ApplyWeather(WeatherNow? w)
    {
        bool show = w != null;
        if (w is WeatherNow now)
        {
            string glyph = WeatherView.Glyph(now.Kind, now.IsDay);
            string about = WeatherView.Describe(now);
            CompactWeatherGlyph.Text = glyph;
            CompactWeatherTemp.Text = now.TempText;
            HubWeatherGlyph.Text = glyph;
            HubWeatherTemp.Text = now.TempText;
            HubWeather.ToolTip = about;
            System.Windows.Automation.AutomationProperties.SetName(HubWeather, about);
        }
        var v = show ? Visibility.Visible : Visibility.Collapsed;
        CompactWeather.Visibility = v;
        HubWeather.Visibility = v;
        UpdateGameText(); // игровая строка занимает место погоды

        if (show == _weatherShown) return;
        _weatherShown = show;
        if (_state == IslandState.Compact && !IsMusicPlaying) GoCompact(); // ширина свёрнутой пилюли поменялась
    }

    /// <summary>Свёрнутая пилюля без музыки: шире на место под погоду, только пока она показана.</summary>
    private Size CompactSizeNow() =>
        _weatherShown ? new Size(CompactSize.Width + WeatherView.CompactExtraWidth, CompactSize.Height) : CompactSize;
}
