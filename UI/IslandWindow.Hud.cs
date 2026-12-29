using System;
using System.Windows;
using DynamicIsland.Core;
using DynamicIsland.Services;

namespace DynamicIsland.UI;

// HUD громкости/микрофона/яркости в пилюле. Переиспользует слой уведомления: без новых таймеров и анимаций,
// при перетаскивании ползунка только обновляем текст и перезапускаем уже существующий таймер.
public partial class IslandWindow
{
    private bool _hudActive;
    private HudKind? _hudKind; // null — HUD раскладки: клик по нему ничего не переключает
    private SystemHudService? _hudService;

    internal void AttachHud(SystemHudService hud)
    {
        _hudService = hud;
        hud.Shown += OnHud;
        AttachMic(hud);
    }

    // клик по пилюле, пока показан HUD громкости = вкл/выкл звук. HUD обновится по событию Shown (без таймеров).
    private bool TryHudClick()
    {
        if (!_hudActive || _state != IslandState.Notification || _hudKind is not HudKind k || !HudView.ClickTogglesMute(k) || _hudService == null) return false;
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

    private void ShowHud(HudEvent ev) =>
        ShowHudCore(ev.Kind, HudView.Title(ev.Kind), HudView.Body(ev), HudFilter.Glyph(ev), HudView.Fill(ev), bar: !HudView.IsLock(ev.Kind));

    // ---------- смена раскладки — тот же HUD, что Caps/Num: «RU»/«EN» крупно, имя языка ниже, без полосы ----------

    private KeyboardLayoutService? _layout;

    internal void AttachLayout(KeyboardLayoutService layout)
    {
        _layout = layout;
        layout.Changed += OnLayoutChanged;
    }

    private void DetachLayout()
    {
        if (_layout != null) _layout.Changed -= OnLayoutChanged;
        _layout = null;
    }

    private void OnLayoutChanged(LayoutChange ch)
    {
        try { ShowHudCore(null, ch.Short, ch.Name, LayoutGlyph, 0, bar: false); }
        catch (Exception ex) { Log.Write($"layout hud failed: {ex.GetType().Name}"); }
    }

    internal const string LayoutGlyph = ""; // Keyboard (Segoe Fluent Icons)

    private void ShowHudCore(HudKind? kind, string title, string body, string glyph, double fill, bool bar, TimeSpan? duration = null, bool takeOver = false)
    {
        if (Dormant) return;
        if (_state == IslandState.Compact) DropStaleHover(); // залипший «курсор над пилюлей» не должен глушить HUD (TV-164)
        bool update = _hudActive && _state == IslandState.Notification;
        // Не перебиваем уведомление и раскрытую пилюлю (наведение, плеер): HUD — только поверх свёрнутой
        if (takeOver)
        {
            // кнопка кода 2FA: поверх свёрнутой пилюли и поверх уже показанного уведомления, но не поверх раскрытой
            if (_state is not (IslandState.Compact or IslandState.Notification) || (_state == IslandState.Compact && _hovered)) return;
            if (!update && _state == IslandState.Notification) _notifTimer.Stop();
        }
        else if (!update && (_state != IslandState.Compact || _hovered)) return;

        _hudKind = kind;
        NotifApp.Visibility = Visibility.Collapsed;
        NotifTitle.Text = title;
        NotifBody.Text = body;
        NotifBody.Visibility = Visibility.Visible;
        NotifIconBrush.ImageSource = null;
        NotifGlyph.Text = glyph;
        HudScale.ScaleX = fill;
        HudBar.Visibility = bar ? Visibility.Visible : Visibility.Collapsed;

        if (!update)
        {
            _hudActive = true;
            _current = new IslandItem { Title = title, Duration = HudView.Duration };
            _pendingFinish = false;
            _state = IslandState.Notification;
            _clockTimer.Stop();
            _collapseTimer.Stop();
            ShowLayer(NotifLayer);
            AnimateTo(NotifSize);
        }
        _notifTimer.Stop();
        _notifTimer.Interval = duration ?? HudView.Duration;
        _notifTimer.Start();
    }

    private void ResetHud()
    {
        ResetOtp();
        if (!_hudActive) return;
        _hudActive = false;
        HudBar.Visibility = Visibility.Collapsed;
    }
}
