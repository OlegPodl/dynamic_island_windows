using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace DynamicIsland.UI;

/// <summary>
/// Оформление окна настроек под Windows 11: светлая/тёмная тема по системе, акцентный цвет,
/// фон Mica (на Windows 10 — сплошной цвет). Работает только пока окно открыто.
/// </summary>
internal static class SettingsTheme
{
    public static bool SystemUsesLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is not int v || v != 0;
        }
        catch { return true; }
    }

    /// <summary>Акцентный цвет Windows (DWM хранит его как ABGR); по умолчанию — синий Windows 11.</summary>
    public static Color AccentColor()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (key?.GetValue("AccentColor") is int abgr)
                return Color.FromRgb((byte)(abgr & 0xFF), (byte)((abgr >> 8) & 0xFF), (byte)((abgr >> 16) & 0xFF));
        }
        catch { }
        return Color.FromRgb(0x00, 0x67, 0xC0);
    }

    /// <summary>Mica есть с Windows 11 22H2 (сборка 22621).</summary>
    public static bool MicaSupported => Environment.OSVersion.Version.Build >= 22621;

    /// <summary>Кисти темы в ресурсы окна; разметка берёт их через DynamicResource.</summary>
    public static void ApplyBrushes(ResourceDictionary r, bool light, bool mica)
    {
        var accent = AccentColor();
        // Акцент должен читаться на фоне темы: тёмный (или почти чёрный) акцент на тёмной теме
        // осветляем, слишком светлый на светлой — затемняем
        var accentShown = light ? DarkenTo(accent, 0.40) : LightenTo(accent, 0.60);

        Set(r, "WindowBg", mica ? Colors.Transparent : light ? Rgb(0xF3, 0xF3, 0xF3) : Rgb(0x20, 0x20, 0x20));
        Set(r, "CardBg", light ? Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x0D, 0xFF, 0xFF, 0xFF));
        Set(r, "CardStroke", light ? Color.FromArgb(0x0F, 0x00, 0x00, 0x00) : Color.FromArgb(0x19, 0x00, 0x00, 0x00));
        Set(r, "TextPrimary", light ? Color.FromArgb(0xE4, 0, 0, 0) : Colors.White);
        Set(r, "TextSecondary", light ? Color.FromArgb(0x9E, 0, 0, 0) : Color.FromArgb(0xC5, 0xFF, 0xFF, 0xFF));
        Set(r, "ControlBg", light ? Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x0F, 0xFF, 0xFF, 0xFF));
        Set(r, "ControlBgHover", light ? Color.FromArgb(0x80, 0xF9, 0xF9, 0xF9) : Color.FromArgb(0x15, 0xFF, 0xFF, 0xFF));
        Set(r, "ControlStroke", light ? Color.FromArgb(0x29, 0, 0, 0) : Color.FromArgb(0x23, 0xFF, 0xFF, 0xFF));
        Set(r, "TrackOff", light ? Color.FromArgb(0x72, 0, 0, 0) : Color.FromArgb(0x8B, 0xFF, 0xFF, 0xFF));
        Set(r, "SliderRest", light ? Color.FromArgb(0x40, 0, 0, 0) : Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)); // незаполненная часть ползунка
        Set(r, "Accent", accentShown);
        Set(r, "OnAccent", light ? Colors.White : Colors.Black);
        Set(r, "Danger", light ? Rgb(0xC4, 0x2B, 0x1C) : Rgb(0xFF, 0x99, 0xA4));
        Set(r, "Success", light ? Rgb(0x0F, 0x7B, 0x0F) : Rgb(0x6C, 0xCB, 0x5F));
    }

    /// <summary>Тёмная рамка/заголовок и фон Mica через DWM.</summary>
    public static void ApplyWindowChrome(Window w, bool light, bool mica)
    {
        var hwnd = new WindowInteropHelper(w).Handle;
        if (hwnd == IntPtr.Zero) return;

        int dark = light ? 0 : 1;
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

        if (!mica) return;
        if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } ct) ct.BackgroundColor = Colors.Transparent;
        var margins = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        DwmExtendFrameIntoClientArea(hwnd, ref margins);
        int backdrop = DWMSBT_MAINWINDOW;
        DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
    }

    private static void Set(ResourceDictionary r, string key, Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        r[key] = b;
    }

    private static Color Rgb(byte r, byte g, byte b) => Color.FromRgb(r, g, b);

    /// <summary>Относительная яркость 0..1 (как в WCAG, без гамма-коррекции — для порога хватает).</summary>
    internal static double Luminance(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    /// <summary>Смешивает с белым, пока яркость не дойдёт до min.</summary>
    internal static Color LightenTo(Color c, double min)
    {
        for (int i = 0; i < 40 && Luminance(c) < min; i++)
            c = Mix(c, Colors.White, 0.1);
        return c;
    }

    /// <summary>Смешивает с чёрным, пока яркость не опустится до max.</summary>
    internal static Color DarkenTo(Color c, double max)
    {
        for (int i = 0; i < 40 && Luminance(c) > max; i++)
            c = Mix(c, Colors.Black, 0.1);
        return c;
    }

    private static Color Mix(Color a, Color b, double k) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * k), (byte)Math.Round(a.G + (b.G - a.G) * k), (byte)Math.Round(a.B + (b.B - a.B) * k));

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    private const int DWMSBT_MAINWINDOW = 2; // Mica

    [StructLayout(LayoutKind.Sequential)]
    private struct MARGINS { public int Left, Right, Top, Bottom; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS margins);
}
