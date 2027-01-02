using System;
using System.Collections.Generic;
using System.Windows;
using DynamicIsland.Core;
using DynamicIsland.Interop;

namespace DynamicIsland.UI;

// громкость приложения текущего медиа-сеанса — ползунок в плитке плеера хаба и на экране плеера.
// Привязка к аудиосессии (AppVolume.Attach) живёт только пока виден хаб с плеером или экран плеера: опроса нет,
// события приходят из COM-потока и переносятся в UI через Dispatcher. Нет сессии (звук ещё не играл) — ползунки скрыты.
public partial class IslandWindow
{
    private AppVolume? _appVolume;
    private string _volumeAumid = "";   // к кому привязаны сейчас; "" — ни к кому
    private VolumeBar? _hubVolume, _playerVolume;

    private void InitVolumeBars()
    {
        var style = (Style)FindResource("IslandButton");
        _hubVolume = new VolumeBar(style, "HubVolume") { Visibility = Visibility.Collapsed };
        _playerVolume = new VolumeBar(style, "PlayerVolume") { Visibility = Visibility.Collapsed };
        HubVolumeHost.Child = _hubVolume;
        PlayerVolumeHost.Child = _playerVolume;
        foreach (var bar in new[] { _hubVolume, _playerVolume })
        {
            bar.VolumeChosen += v => { try { _appVolume?.SetVolume(v); RememberVolume(v); } catch (Exception ex) { Log.Write($"volume set failed: {ex.GetType().Name}"); } };
            bar.MuteToggled += ToggleMute;
        }
    }

    private bool _volDirty;

    /// <summary>TV-181: запомнить выбранный уровень в памяти; на диск (settings.json) — один раз при отвязке (хаб закрыт, трек сменён), без таймеров.</summary>
    private void RememberVolume(float v)
    {
        if (!_settings.RememberAppVolume || _volumeAumid == "") return;
        _settings.AppVolumes ??= new Dictionary<string, float>();
        AppVolumeMemory.Remember(_settings.AppVolumes, _volumeAumid, v);
        _appVolume?.SetRestoreLevel(AppVolumeMemory.Recall(_settings.AppVolumes, _volumeAumid));
        _volDirty = true;
    }

    private void ToggleMute()
    {
        try
        {
            if (_appVolume == null || !_appVolume.Read(out _, out var muted)) return;
            _appVolume.SetMute(!muted);
            ShowVolume();
        }
        catch (Exception ex) { Log.Write($"volume mute failed: {ex.GetType().Name}"); }
    }

    /// <summary>Нужна ли привязка: хаб с плеером в слоте A или экран плеера, пилюля не спит, есть медиа.</summary>
    private bool WantVolume => !Dormant && _media != null
        && ((_state == IslandState.Hover && ((_currentLayer == HubLayer && HubPlayerTile.Visibility == Visibility.Visible) || _currentLayer == MediaLayer))
            || WantEqLevel
            || WantVolumeRestore); // TV-181: пока играет приложение с запомненной громкостью, подписка на новые сессии держится (без опроса)

    private bool WantVolumeRestore => _settings.RememberAppVolume && AppVolumeMemory.Recall(_settings.AppVolumes, _media?.AppId) != null; // TV-166: эквалайзер в такт на свёрнутой пилюле тоже читает уровень сессии

    /// <summary>Привязать/отвязать по текущему виду. Дёшево: ничего не делает, если ничего не изменилось.</summary>
    private void UpdateVolumeAttach()
    {
        try
        {
            var want = WantVolume ? _media!.AppId ?? "" : "";
            if (want == _volumeAumid && (want == "" || _appVolume != null)) { if (want != "") ShowVolume(); return; }

            if (want == "")
            {
                DetachVolume();
                return;
            }
            DetachVolume();
            _appVolume = new AppVolume();
            _appVolume.Changed += OnAppVolumeChanged;
            _appVolume.ExternalChanged += OnAppVolumeExternal;
            _volumeAumid = want;
            _appVolume.SetRestoreLevel(_settings.RememberAppVolume ? AppVolumeMemory.Recall(_settings.AppVolumes, want) : null);
            bool ok = _appVolume.Attach(want, out _, out _);
            Log.Write(AppVolumeMatch.AttachLine(want, ok));
            if (!ok) SetVolumeBarsVisible(false);
            else ShowVolume();
        }
        catch (Exception ex) { Log.Write($"volume attach failed: {ex.GetType().Name}"); DetachVolume(); }
    }

    private void DetachVolume()
    {
        if (_volDirty) { _volDirty = false; try { _settings.Save(); } catch { } }
        var v = _appVolume;
        _appVolume = null;
        _volumeAumid = "";
        if (v != null)
        {
            v.Changed -= OnAppVolumeChanged;
            v.ExternalChanged -= OnAppVolumeExternal;
            try { v.Dispose(); } catch { }
        }
        SetVolumeBarsVisible(false);
    }

    /// <summary>TV-181: уровень, выставленный в микшере Windows (не нашим ползунком), тоже запоминается. Событие уже подписано — опроса нет.</summary>
    private void OnAppVolumeExternal(float volume) =>
        Dispatcher.BeginInvoke(new Action(() => { if (_appVolume != null && volume > 0f) RememberVolume(volume); }));

    private void OnAppVolumeChanged(float volume, bool muted) =>
        Dispatcher.BeginInvoke(new Action(() => { if (_appVolume != null) ApplyVolumeToBars(volume, muted); }));

    private void ShowVolume()
    {
        if (_appVolume != null && _appVolume.Read(out var v, out var m)) ApplyVolumeToBars(v, m);
        else SetVolumeBarsVisible(false); // сессия исчезла (приложение закрыло звук) — ползунок не рисуем
    }

    private void ApplyVolumeToBars(float volume, bool muted)
    {
        SetVolumeBarsVisible(true);
        _hubVolume?.SetState(volume, muted);
        _playerVolume?.SetState(volume, muted);
    }

    private void SetVolumeBarsVisible(bool on)
    {
        var v = on ? Visibility.Visible : Visibility.Collapsed;
        if (_hubVolume != null) _hubVolume.Visibility = v;
        if (_playerVolume != null) _playerVolume.Visibility = v;
    }
}
