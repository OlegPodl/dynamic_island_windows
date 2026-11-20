using System;
using System.Windows;
using DynamicIsland.Core;
using DynamicIsland.Services;

namespace DynamicIsland.UI;

// TV-39ui: HUD громкости/микрофона/яркости в пилюле. Переиспользует слой уведомления: без новых таймеров и анимаций,
// при перетаскивании ползунка только обновляем текст и перезапускаем уже существующий таймер.
public partial class IslandWindow
{
    private bool _hudActive;
    private HudKind _hudKind;
    private SystemHudService? _hudService;

    internal void AttachHud(SystemHudService hud)
    {
        _hudService = hud;
        hud.Shown += OnHud;
    }

    // TV-44ui: клик по пилюле, пока показан HUD громкости = вкл/выкл звук. HUD обновится по событию Shown (без таймеров).
    private bool TryHudClick()
    {
        if (!_hudActive || _state != IslandState.Notification || !HudView.ClickTogglesMute(_hudKind) || _hudService == null) return false;
        try { _hudService.ToggleOutputMute(); }
        catch (Exception ex) { Log.Write($"hud mute failed: {ex.Message}"); }
        return true;
    }

    internal void AttachLockKeys(LockKeysService lk) => lk.Shown += OnHud;

    private void OnHud(HudEvent ev)
    {
        // событие приходит на UI-поток, но любая ошибка не должна ронять пилюлю
        try { ShowHud(ev); }
        catch (Exception ex) { Log.Write($"hud failed: {ex.Message}"); }
    }

    private void ShowHud(HudEvent ev)
    {
        if (Dormant) return;
        bool update = _hudActive && _state == IslandState.Notification;
        // Не перебиваем уведомление и раскрытую пилюлю (наведение, плеер): HUD — только поверх свёрнутой
        if (!update && (_state != IslandState.Compact || _hovered)) return;

        _hudKind = ev.Kind;
        NotifApp.Visibility = Visibility.Collapsed;
        NotifTitle.Text = HudView.Title(ev.Kind);
        NotifBody.Text = HudView.Body(ev);
        NotifBody.Visibility = Visibility.Visible;
        NotifIconBrush.ImageSource = null;
        NotifGlyph.Text = HudFilter.Glyph(ev);
        HudScale.ScaleX = HudView.Fill(ev);
        HudBar.Visibility = HudView.IsLock(ev.Kind) ? Visibility.Collapsed : Visibility.Visible;

        if (!update)
        {
            _hudActive = true;
            _current = new IslandItem { Title = HudView.Title(ev.Kind), Duration = HudView.Duration };
            _pendingFinish = false;
            _state = IslandState.Notification;
            _clockTimer.Stop();
            _collapseTimer.Stop();
            ShowLayer(NotifLayer);
            AnimateTo(NotifSize);
        }
        _notifTimer.Stop();
        _notifTimer.Interval = HudView.Duration;
        _notifTimer.Start();
    }

    private void ResetHud()
    {
        if (!_hudActive) return;
        _hudActive = false;
        HudBar.Visibility = Visibility.Collapsed;
    }
}
