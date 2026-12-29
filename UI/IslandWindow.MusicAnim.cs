using System;

using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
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

    /// <summary>«Дыхание» обложки в плеере хаба: только пока играет, хаб на экране и окно не спит; 8 кадр/с, остановка возвращает масштаб 1.</summary>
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
                RepeatBehavior = RepeatBehavior.Forever,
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
}
