using System.Windows.Media;

namespace DynamicIsland.Core;

/// <summary>Цвет значка на круглой кнопке паузы: круг цвета текста темы, значок чёрный или белый — с большим контрастом.</summary>
public static class PlayGlyph
{
    public static Color For(byte r, byte g, byte b)
    {
        double l = CoverAccent.Luminance(r, g, b);
        var dark = Color.FromRgb(0x10, 0x10, 0x10);
        var light = Colors.White;
        return CoverAccent.Contrast(l, CoverAccent.Luminance(dark.R, dark.G, dark.B)) >=
               CoverAccent.Contrast(l, CoverAccent.Luminance(255, 255, 255)) ? dark : light;
    }
}
