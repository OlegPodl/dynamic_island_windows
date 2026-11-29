using System;
using System.Windows.Input;
using DynamicIsland.Core;

namespace DynamicIsland.UI;

// TV-68ui: плитка «Пипетка» в хабе. Пилюля сворачивается, открывается оверлей; клик — HEX в буфер и тост, Esc — отмена.
public partial class IslandWindow
{
    private ColorPickOverlay? _picker;

    private void HubPicker_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // клик не должен дойти до самой пилюли
        if (_picker != null) return;
        try
        {
            GoCompact();
            _picker = new ColorPickOverlay(OnPicked) { PickHwnd = _hwnd };
            _picker.Show();
            _picker.Activate(); // фокус — для Esc
        }
        catch (Exception ex)
        {
            _picker = null;
            Log.Write($"colorpick open failed: {ex.GetType().Name}");
        }
    }

    private void OnPicked(PickedColor? c)
    {
        _picker = null;
        if (c is not PickedColor color) return;
        _queue.Enqueue(new IslandItem
        {
            AppName = "Пипетка",
            Title = $"{color.Hex} скопирован",
            Body = color.Rgb,
            Glyph = "", // Eyedropper
            Duration = TimeSpan.FromSeconds(2),
        });
    }

    private void ClosePicker()
    {
        var p = _picker;
        _picker = null;
        p?.Close();
    }
}
