using System;

using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DynamicIsland.Core;

namespace DynamicIsland.UI;

// TV-166: анимации музыки под одним выключателем «Анимации музыки».
public partial class IslandWindow
{
    private bool _musicAnim = true;
    private ImageSource? _bgCover;     // для какой обложки уже собран фон / сыграно появление
    private bool _breathing;

    /// <summary>Фон плитки плеера из сжатой обложки и плавное появление новой обложки; на тот же трек ничего не пересчитывается.</summary>
    private void ApplyMusicVisuals(ImageSource? cover)
    {
        bool bg = MusicAnim.ShowCoverBackground(_musicAnim, cover is BitmapSource);
        HubPlayerBg.Visibility = bg ? Visibility.Visible : Visibility.Collapsed;
        if (!bg) { _bgCover = null; HubPlayerBgBrush.ImageSource = null; return; }
        if (ReferenceEquals(cover, _bgCover)) return;
        _bgCover = cover;
        try
        {
            var src = (BitmapSource)cover!;
            var (w, h) = MusicAnim.BlurSize(src.PixelWidth, src.PixelHeight);
            var small = new TransformedBitmap(src, new ScaleTransform((double)w / src.PixelWidth, (double)h / src.PixelHeight));
            small.Freeze();
            HubPlayerBgBrush.ImageSource = small;
            RenderOptions.SetBitmapScalingMode(HubPlayerBgBrush, BitmapScalingMode.Linear);
        }
        catch (Exception ex) { Log.Write("cover bg failed: " + ex.GetType().Name); HubPlayerBg.Visibility = Visibility.Collapsed; return; }
        // Новая обложка проявляется плавно (один раз на смену трека; в покое ничего не крутится)
        var motion = MotionPolicy.For(_calmMotion, SystemParameters.ClientAreaAnimation);
        if (!motion.Instant)
            HubCoverBrush.BeginAnimation(Brush.OpacityProperty,
                new DoubleAnimation(0.15, 1, TimeSpan.FromMilliseconds(MusicAnim.CoverFadeMs)) { FillBehavior = FillBehavior.Stop });
    }

    /// <summary>«Дыхание» обложки в плеере хаба: только пока играет, хаб на экране и окно не спит; 6 кадр/с, первые 6 с, остановка возвращает масштаб 1.</summary>
    private void UpdateCoverBreath()
    {
        var motion = MotionPolicy.For(_calmMotion, SystemParameters.ClientAreaAnimation);
        bool run = MusicAnim.ShouldBreathe(_musicAnim, IsMusicPlaying, _currentLayer == HubLayer && HubPlayerTile.Visibility == Visibility.Visible, Dormant, motion.Instant);
        if (run == _breathing) return;
        _breathing = run;
        if (run)
        {
            var anim = new DoubleAnimation(1.0, MusicAnim.BreathScale, TimeSpan.FromMilliseconds(MusicAnim.BreathPeriodMs / 2.0))
            {
                AutoReverse = true,
                RepeatBehavior = new RepeatBehavior(TimeSpan.FromSeconds(MusicAnim.BreathRunSeconds)),
                FillBehavior = FillBehavior.Stop,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            };
            Timeline.SetDesiredFrameRate(anim, MusicAnim.BreathFps);
            HubCoverScale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
            HubCoverScale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
        }
        else
        {
            HubCoverScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            HubCoverScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            HubCoverScale.ScaleX = HubCoverScale.ScaleY = 1;
        }
    }

    // ---------- Эквалайзер в такт (TV-166): уровень звука сессии плеера, 10 Гц, только пока полоски видны и музыка играет ----------

    private DispatcherTimer? _eqTimer;
    private readonly LevelNorm _eqNorm = new();
    private double[]? _eqLast;

    /// <summary>Свёрнутая пилюля с играющей музыкой, выключатель включён — нужна привязка к аудиосессии ради уровня.</summary>
    private bool WantEqLevel => _musicAnim && !Dormant && _currentLayer == CompactMediaLayer && IsMusicPlaying;

    /// <summary>Есть уровень (привязка к сессии удалась) — полоски двигает звук, иначе прежняя анимация на 10 с.</summary>
    private void RefreshEqualizer(bool run)
    {
        bool level = run && _musicAnim && _appVolume != null;
        if (level)
        {
            SetEqualizer(false);
            if (_eqTimer == null)
            {
                _eqNorm.Reset();
                _eqTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
                _eqTimer.Tick += (_, _) => EqLevelTick();
                _eqTimer.Start();
            }
            return;
        }
        if (_eqTimer != null)
        {
            _eqTimer.Stop();
            _eqTimer = null;
            _eqLast = null;
            foreach (var b in new[] { Eq1, Eq2, Eq3, Eq4 }) ((ScaleTransform)b.RenderTransform).ScaleY = 0.35;
        }
        SetEqualizer(run);
    }

    private void EqLevelTick()
    {
        try
        {
            if (_appVolume == null) return;
            var bars = MusicAnim.EqBars(_eqNorm.Next(_appVolume.GetAudioLevel()));
            if (bars == null) return;
            bars = MusicAnim.QuantizeBars(bars);
            if (MusicAnim.SameBars(_eqLast, bars)) return; // ничего видимо не изменилось — окно не перерисовываем
            _eqLast = bars;
            var els = new[] { Eq1, Eq2, Eq3, Eq4 };
            for (int i = 0; i < els.Length; i++) ((ScaleTransform)els[i].RenderTransform).ScaleY = bars[i];
        }
        catch (Exception ex) { Log.Write("eq level failed: " + ex.GetType().Name); }
    }
}
