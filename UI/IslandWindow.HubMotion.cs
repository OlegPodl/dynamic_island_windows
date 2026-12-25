using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DynamicIsland.Core;

namespace DynamicIsland.UI;

// Микро-анимации хаба (TV-134). Всё по событию: тап по строке, зажатие «Стоп», смена состояния Pomodoro.
// Постоянных таймеров нет; длительности берутся из MotionPolicy (без системных анимаций — мгновенно).
public partial class IslandWindow
{
    private const double NotifRowHeight = 30;
    private const double NotifExpandedMax = 100;
    private readonly HoldGuard _stopHold = new();
    private bool? _pomoRowIdle;

    private Duration QuickDuration() =>
        TimeSpan.FromMilliseconds(MotionPolicy.QuickMs(MotionPolicy.For(_calmMotion, SystemParameters.ClientAreaAnimation)));

    // ---------- 1. уведомление раскрывается по тапу на весь текст ----------

    private static bool RowOpen(Grid row) => row.Tag is true;

    private void ToggleNotifRow(Grid row, StackPanel text)
    {
        bool open = !RowOpen(row);
        row.Tag = open;
        // раскрытая строка занимает весь список — остальные на время скрываем, чтобы ничего не вылезло за плитку
        foreach (var other in HubNotifList.Children.OfType<Grid>().Where(g => g != row))
            other.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        if (text.Children.Count > 1 && text.Children[1] is TextBlock body)
        {
            body.TextWrapping = open ? TextWrapping.Wrap : TextWrapping.NoWrap;
            body.TextTrimming = open ? TextTrimming.None : TextTrimming.CharacterEllipsis;
        }
        double target = NotifRowHeight;
        if (open)
        {
            double w = Math.Max(60, HubNotifList.ActualWidth - 56);
            text.Measure(new Size(w, double.PositiveInfinity));
            target = Math.Min(NotifExpandedMax, Math.Max(NotifRowHeight, text.DesiredSize.Height + 4));
        }
        double from = row.ActualHeight > 0 ? row.ActualHeight : NotifRowHeight;
        var d = QuickDuration();
        if (d.TimeSpan == TimeSpan.Zero || Math.Abs(from - target) < 0.5) { row.Height = target; return; }
        var anim = new DoubleAnimation(from, target, d) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut } };
        anim.Completed += (_, _) => { row.BeginAnimation(HeightProperty, null); row.Height = target; };
        row.BeginAnimation(HeightProperty, anim);
    }

    // ---------- 2. «Стоп» Pomodoro — удержание ----------

    /// <summary>Масштаб заполнения. Преобразование из шаблона заморожено (анимировать нельзя), поэтому подменяем своим.</summary>
    private static ScaleTransform? HoldScale(Button b)
    {
        if (b.Template.FindName("HoldFill", b) is not FrameworkElement fill) return null;
        if (fill.RenderTransform is not ScaleTransform { IsFrozen: false } t)
            fill.RenderTransform = t = new ScaleTransform(0, 1);
        return t;
    }

    private void HubStop_Down(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is not Button b) return;
        _stopHold.MouseDown();
        var scale = HoldScale(b);
        if (scale == null) return;
        var fill = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(MotionPolicy.HoldMs));
        fill.Completed += (_, _) =>
        {
            // анимация могла быть прервана отпусканием: тогда Completed не приходит, а если пришёл — кнопка ещё зажата
            if (!b.IsMouseOver || !b.IsPressed) return;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.ScaleX = 0;
            try { _pomodoro?.Cancel(); UpdateHubPomodoro(); }
            catch (Exception ex) { Log.Write($"hub pomodoro hold-stop failed: {ex.GetType().Name}"); }
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, fill);
    }

    private void HubStop_Up(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is not Button b) return;
        if (e is not System.Windows.Input.MouseButtonEventArgs) _stopHold.Reset(); // ушли с кнопки, не отпустив: Click не придёт
        var scale = HoldScale(b);
        if (scale == null) return;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, null); // отпустили раньше — заполнение исчезает, ничего не происходит
        scale.ScaleX = 0;
    }

    // ---------- 5. перемотка в плитке плеера хаба: отметка времени над ползунком (только пока зажат) ----------

    private void HubProgress_Down(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        BeginSeek(HubProgress, FractionAtMouse(e, HubProgressTrack), e);
        if (_progressDragging) ShowSeekTip(true);
    }

    private void HubProgress_Move(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_progressDragging) return;
        _progressFraction = FractionAtMouse(e, HubProgressTrack);
        RenderProgress();
        ShowSeekTip(false);
    }

    private void HubProgress_Up(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        HideSeekTip();
        EndSeek(HubProgress, FractionAtMouse(e, HubProgressTrack), e);
    }

    private void HubProgress_Lost(object sender, System.Windows.Input.MouseEventArgs e)
    {
        HideSeekTip();
        Progress_Lost(sender, e);
    }

    private void ShowSeekTip(bool animate)
    {
        var p = _media?.Progress;
        if (p == null) return;
        HubSeekTipText.Text = TrackProgress.Format(TimeSpan.FromSeconds(p.Duration.TotalSeconds * _progressFraction));
        HubSeekTip.Visibility = Visibility.Visible;
        HubSeekTip.UpdateLayout();
        double w = HubProgressTrack.ActualWidth;
        double x = Math.Clamp(_progressFraction * w - HubSeekTip.ActualWidth / 2, 0, Math.Max(0, w - HubSeekTip.ActualWidth));
        HubSeekTip.Margin = new Thickness(x, -22, 0, 0);
        var d = QuickDuration();
        if (!animate || d.TimeSpan == TimeSpan.Zero) return;
        var grow = new DoubleAnimation(0.6, 1, d) { EasingFunction = new BackEase { Amplitude = 0.4, EasingMode = EasingMode.EaseOut } };
        HubSeekTipScale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        HubSeekTipScale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        HubSeekTip.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, d));
    }

    private void HideSeekTip()
    {
        HubSeekTip.BeginAnimation(OpacityProperty, null);
        HubSeekTip.Visibility = Visibility.Collapsed;
    }

    // ---------- 6. хаб «уходит вглубь» под подэкран и возвращается (масштаб + прозрачность, без размытия) ----------

    private bool IsSubscreenLayer(UIElement? l) => l != null && l != HubLayer && l != CompactLayer && l != CompactMediaLayer && l != NotifLayer;

    /// <summary>Вызывается из ShowLayer до смены слоя: prev — слой, который сейчас виден.</summary>
    private void DepthTransition(UIElement? prev, UIElement target)
    {
        if (prev == null || prev == target) return;
        var move = LayerDepth.For(prev == HubLayer, IsSubscreenLayer(prev), target == HubLayer, IsSubscreenLayer(target));
        if (move == DepthMove.None) return;
        int ms = MotionPolicy.QuickMs(MotionPolicy.For(_calmMotion, SystemParameters.ClientAreaAnimation)) + 60;
        if (ms <= 60) return; // без анимаций — как раньше
        if (move == DepthMove.Dive) { Scale(prev, 1, 0.96, ms); Scale(target, 1.04, 1, ms); }
        else Scale(target, 0.96, 1, ms);
    }

    private static void Scale(UIElement el, double from, double to, int ms)
    {
        el.RenderTransformOrigin = new Point(0.5, 0.5);
        if (el.RenderTransform is not ScaleTransform { IsFrozen: false } t) el.RenderTransform = t = new ScaleTransform(1, 1);
        var a = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop, // после перехода слой снова обычного размера
        };
        t.BeginAnimation(ScaleTransform.ScaleXProperty, a);
        t.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    // ---------- 7. завершение: галочка «выпрыгивает» и вспыхивает подсветкой (один раз) ----------

    private static readonly Color BoxRest = Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF);

    /// <summary>Любой показ уведомления сбрасывает следы прошлой вспышки; для завершения запускает её заново.</summary>
    private void PlayDoneMark(bool celebrate)
    {
        NotifGlyphScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        NotifGlyphScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        NotifGlyphScale.ScaleX = NotifGlyphScale.ScaleY = 1;
        NotifBoxBrush.BeginAnimation(SolidColorBrush.ColorProperty, null);
        NotifBoxBrush.Color = BoxRest;
        if (!celebrate) return;
        int ms = MotionPolicy.QuickMs(MotionPolicy.For(_calmMotion, SystemParameters.ClientAreaAnimation));
        if (ms == 0) return; // без анимаций — просто галочка
        var pop = new DoubleAnimation(0.4, 1, TimeSpan.FromMilliseconds(ms * 2))
        {
            EasingFunction = new BackEase { Amplitude = 0.6, EasingMode = EasingMode.EaseOut },
        };
        NotifGlyphScale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        NotifGlyphScale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
        var accent = (TryFindResource("IslandAccent") as SolidColorBrush)?.Color ?? Colors.White;
        NotifBoxBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(Color.FromArgb(0xB0, accent.R, accent.G, accent.B), BoxRest, TimeSpan.FromMilliseconds(ms * 5))
        {
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut },
        });
    }

    // ---------- 3. чипы 5/15/Фокус ↔ Пауза/Стоп: плавная подмена ----------

    private void AnimatePomoRowSwap(bool toIdle)
    {
        var d = QuickDuration();
        if (d.TimeSpan == TimeSpan.Zero) return;
        var t = new TranslateTransform(toIdle ? -14 : 18, 0);
        HubPomoChips.RenderTransform = t;
        HubPomoChips.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, d));
        t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(t.X, 0, d) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut } });
        HubPomoRowText.BeginAnimation(OpacityProperty, new DoubleAnimation(0.25, 0.85, d));
    }
}
