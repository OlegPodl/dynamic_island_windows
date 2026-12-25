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
