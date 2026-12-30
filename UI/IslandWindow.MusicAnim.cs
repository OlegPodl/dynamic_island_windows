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
    private void ApplyMusicVisuals(ImageSource? cover, bool fade = true)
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
        if (fade && !motion.Instant)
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
    private readonly double[] _eqBars = new double[4], _eqLast = new double[4], _eqHist = new double[MusicAnim.EqHistory];
    private bool _eqHasLast;
    private int _eqQuiet;
    private ScaleTransform[]? _eqScales;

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
                _eqQuiet = 0;
                _eqHasLast = false;
                Array.Clear(_eqHist);
                _eqScales ??= new[] { (ScaleTransform)Eq1.RenderTransform, (ScaleTransform)Eq2.RenderTransform, (ScaleTransform)Eq3.RenderTransform, (ScaleTransform)Eq4.RenderTransform };
                _eqTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(MusicAnim.EqActiveMs) };
                _eqTimer.Tick += (_, _) => EqLevelTick();
                _eqTimer.Start();
            }
            return;
        }
        if (_eqTimer != null)
        {
            _eqTimer.Stop();
            _eqTimer = null;
            _eqHasLast = false;
            foreach (var b in new[] { Eq1, Eq2, Eq3, Eq4 }) ((ScaleTransform)b.RenderTransform).ScaleY = 0.35;
        }
        SetEqualizer(run);
    }

    private void EqLevelTick()
    {
        try
        {
            if (_appVolume == null || _eqTimer == null || _eqScales == null) return;
            double level = _eqNorm.Next(_appVolume.GetAudioLevel());
            if (level < 0) return; // нет уровня
            MusicAnim.PushLevel(_eqHist, level);
            if (!MusicAnim.EqBarsFromHistory(_eqHist, _eqBars)) return;
            // тишина/пауза — опрашиваем реже (500 мс), звук вернулся — снова 10 Гц
            _eqQuiet = level < MusicAnim.EqQuietLevel ? Math.Min(_eqQuiet + 1, MusicAnim.EqQuietTicks) : 0;
            var want = TimeSpan.FromMilliseconds(MusicAnim.EqIntervalMs(_eqQuiet));
            if (_eqTimer.Interval != want) _eqTimer.Interval = want;
            MusicAnim.QuantizeInPlace(_eqBars);
            if (_eqHasLast && MusicAnim.SameBars(_eqLast, _eqBars)) return; // ничего видимо не изменилось — окно не перерисовываем
            Array.Copy(_eqBars, _eqLast, 4);
            _eqHasLast = true;
            for (int i = 0; i < 4; i++) _eqScales[i].ScaleY = _eqBars[i];
        }
        catch (Exception ex) { Log.Write("eq level failed: " + ex.GetType().Name); }
    }

    /// <summary>Хаб закрыт — фон плитки плеера не держим (пересоберётся при открытии хаба).</summary>
    private void ReleaseCoverBg()
    {
        _bgCover = null;
        HubPlayerBgBrush.ImageSource = null;
    }

    private DispatcherTimer? _hubTrimTimer;
    private DateTime? _lastHubTrim;

    /// <summary>После закрытия хаба: через ~10 с сбрасываем рабочий набор (не чаще раза в 5 минут и только если пилюля свёрнута).</summary>
    private void ScheduleHubTrim()
    {
        _hubTrimTimer ??= new DispatcherTimer { Interval = MemoryTrim.AfterHub };
        _hubTrimTimer.Stop();
        _hubTrimTimer.Tick -= HubTrimTick;
        _hubTrimTimer.Tick += HubTrimTick;
        _hubTrimTimer.Start();
    }

    private void HubTrimTick(object? sender, EventArgs e)
    {
        _hubTrimTimer?.Stop(); // одноразовый
        var now = DateTime.UtcNow;
        if (!MemoryTrim.DueAfterHub(_lastHubTrim, now, IsExpanded)) return;
        _lastHubTrim = now;
        DynamicIsland.Interop.WorkingSet.Trim();
    }
}
