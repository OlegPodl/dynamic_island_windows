using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using DynamicIsland.Core;

namespace DynamicIsland.UI;

// Приём 4 (TV-134): обложка плавно переезжает из мини-значка свёрнутой пилюли в карточку плеера хаба и обратно.
// Один «призрак» поверх слоёв только на время перехода (≈ длительность изменения размера пилюли), по событию, без таймеров.
public partial class IslandWindow
{
    private FrameworkElement? _ghostHidden; // настоящая обложка, спрятанная на время перелёта

    /// <summary>Прервать перелёт: вернуть настоящие обложки и убрать призрака (вызывается при любой смене слоя).</summary>
    private void CancelCoverGhost()
    {
        if (CoverGhost.Visibility != Visibility.Visible && _ghostHidden == null) return;
        foreach (var p in new[] { Canvas.LeftProperty, Canvas.TopProperty, WidthProperty, HeightProperty })
            CoverGhost.BeginAnimation(p, null);
        CoverGhost.Visibility = Visibility.Collapsed;
        CompactCoverBox.Opacity = 1;
        HubCoverBox.Opacity = 1;
        _ghostHidden = null;
    }

    private static Rect RectIn(FrameworkElement box, UIElement host)
    {
        var p = box.TranslatePoint(new Point(0, 0), host);
        return new Rect(p, new Size(box.ActualWidth, box.ActualHeight));
    }

    /// <summary>toHub: из мини-обложки в карточку плеера хаба; иначе обратно. Вызывать после ShowLayer.</summary>
    private void MorphCover(bool toHub)
    {
        var motion = MotionPolicy.For(_calmMotion, SystemParameters.ClientAreaAnimation);
        bool hubPlayer = HubPlayerTile.Visibility == Visibility.Visible;
        if (!CoverMorph.ShouldRun(IsMusicPlaying, _media?.Cover != null, hubPlayer, motion)) return;
        try
        {
            CoverGhostHost.UpdateLayout();
            HubPlayerTile.UpdateLayout();
            var hub = RectIn(HubCoverBox, CoverGhostHost);
            var compact = RectIn(CompactCoverBox, CoverGhostHost);
            // слой мини-обложки центрирован по высоте пилюли, а при обратном переходе пилюля ещё высокая — берём высоту свёрнутой
            compact.Y = (CompactMediaSize.Height - compact.Height) / 2;
            if (hub.Width < 1 || compact.Width < 1) return; // раскладка ещё не посчитана — без перелёта
            var from = toHub ? compact : hub;
            var to = toHub ? hub : compact;

            CoverGhostBrush.ImageSource = _media!.Cover;
            Canvas.SetLeft(CoverGhost, from.X); Canvas.SetTop(CoverGhost, from.Y);
            CoverGhost.Width = from.Width; CoverGhost.Height = from.Height;
            CoverGhost.Visibility = Visibility.Visible;
            var landing = toHub ? HubCoverBox : CompactCoverBox;
            var leaving = toHub ? CompactCoverBox : HubCoverBox;
            landing.Opacity = 0; // настоящая обложка на месте появится, когда призрак долетит
            leaving.Opacity = 0; // а уходящую заменяет призрак
            _ghostHidden = landing;

            var d = TimeSpan.FromMilliseconds(motion.DurationMs);
            IEasingFunction ease = motion.Bounces
                ? new BackEase { Amplitude = motion.BounceAmplitude, EasingMode = EasingMode.EaseOut }
                : new SineEase { EasingMode = EasingMode.EaseOut };
            DoubleAnimation Anim(double a, double b) => new(a, b, d) { EasingFunction = ease };
            var done = Anim(from.X, to.X);
            done.Completed += (_, _) =>
            {
                if (_ghostHidden != landing) return; // за это время начался другой переход
                CancelCoverGhost();
            };
            CoverGhost.BeginAnimation(Canvas.LeftProperty, done);
            CoverGhost.BeginAnimation(Canvas.TopProperty, Anim(from.Y, to.Y));
            CoverGhost.BeginAnimation(WidthProperty, Anim(from.Width, to.Width));
            CoverGhost.BeginAnimation(HeightProperty, Anim(from.Height, to.Height));
        }
        catch (Exception ex) { Log.Write($"cover morph failed: {ex.GetType().Name}"); CancelCoverGhost(); }
    }
}
