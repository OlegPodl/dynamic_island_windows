using System;
using System.Drawing;
using System.Runtime.InteropServices;
using DynamicIsland.UI;
using Forms = System.Windows.Forms;

namespace DynamicIsland.Services;

/// <summary>Палитра меню трея (светлая/тёмная, как меню Windows 11). Без GDI: чистые данные — покрыто тестами.</summary>
internal readonly record struct TrayPalette(Color Back, Color Border, Color Text, Color TextDim, Color Hover, Color Separator)
{
    public static TrayPalette For(bool light) => light
        ? new TrayPalette(Color.FromArgb(0xFC, 0xFC, 0xFC), Color.FromArgb(0xE0, 0xE0, 0xE0), Color.FromArgb(0x1A, 0x1A, 0x1A),
            Color.FromArgb(0x60, 0x60, 0x60), Color.FromArgb(0xEE, 0xEE, 0xEE), Color.FromArgb(0xE5, 0xE5, 0xE5))
        : new TrayPalette(Color.FromArgb(0x2C, 0x2C, 0x2C), Color.FromArgb(0x40, 0x40, 0x40), Color.White,
            Color.FromArgb(0xB0, 0xB0, 0xB0), Color.FromArgb(0x3C, 0x3C, 0x3C), Color.FromArgb(0x40, 0x40, 0x40));
}

/// <summary>
/// Оформление меню трея под Windows 11 (TV-35): скругления (DWM), тема по системе, Segoe UI Variable, иконки Segoe Fluent Icons.
/// Остаётся штатным ContextMenuStrip — без новых окон и библиотек; тему читаем при каждом открытии меню, без подписок и таймеров.
/// </summary>
internal static class TrayMenuStyle
{
    public const int ItemHeight = 32, IconColumn = 36, MenuMinWidth = 250;

    private static Font? _text, _icon;

    public static void Apply(Forms.ContextMenuStrip menu)
    {
        var r = new MenuRenderer();
        menu.Renderer = r;
        menu.ShowImageMargin = false;
        menu.ShowCheckMargin = false;
        menu.Font = TextFont;
        menu.Padding = new Forms.Padding(4);
        menu.MinimumSize = new Size(MenuMinWidth, 0);
        foreach (Forms.ToolStripItem it in menu.Items)
        {
            if (it is Forms.ToolStripSeparator) { it.Margin = new Forms.Padding(0, 3, 0, 3); continue; }
            it.AutoSize = false;
            it.Height = ItemHeight;
            it.Width = MenuMinWidth - 8;
            it.Padding = new Forms.Padding(IconColumn, 0, 12, 0);
            it.Margin = new Forms.Padding(0, 1, 0, 1);
        }
        menu.Opening += (_, _) => r.SetTheme(SettingsTheme.SystemUsesLightTheme());
        menu.Opened += (_, _) => RoundCorners(menu.Handle);
    }

    private static Font TextFont => _text ??= Make("Segoe UI Variable Text", "Segoe UI", 9.5f);
    private static Font IconFont => _icon ??= Make("Segoe Fluent Icons", "Segoe MDL2 Assets", 11f);

    private static Font Make(string first, string fallback, float size)
    {
        try { using var _ = new FontFamily(first); return new Font(first, size); }
        catch (ArgumentException) { return new Font(fallback, size); }
    }

    private static void RoundCorners(IntPtr hwnd)
    {
        try
        {
            int round = 2; // DWMCP_ROUND
            DwmSetWindowAttribute(hwnd, 33 /* DWMWA_WINDOW_CORNER_PREFERENCE */, ref round, sizeof(int));
        }
        catch { /* Windows 10: остаётся прямоугольным */ }
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);

    private sealed class MenuRenderer : Forms.ToolStripRenderer
    {
        private TrayPalette _p = TrayPalette.For(true);
        public void SetTheme(bool light) => _p = TrayPalette.For(light);

        protected override void OnRenderToolStripBackground(Forms.ToolStripRenderEventArgs e)
        {
            using var b = new SolidBrush(_p.Back);
            e.Graphics.FillRectangle(b, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(Forms.ToolStripRenderEventArgs e)
        {
            using var pen = new Pen(_p.Border);
            var r = new Rectangle(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            e.Graphics.DrawRectangle(pen, r);
        }

        protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
        {
            var g = e.Graphics;
            var it = e.Item;
            if (it.Selected && it.Enabled)
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using var b = new SolidBrush(_p.Hover);
                using var path = Rounded(new Rectangle(0, 0, it.Width - 1, it.Height - 1), 4);
                g.FillPath(b, path);
            }
            if (it.Tag is string glyph)
            {
                var rect = new Rectangle(0, 0, IconColumn, it.Height);
                Forms.TextRenderer.DrawText(g, glyph, IconFont, rect, _p.Text,
                    Forms.TextFormatFlags.HorizontalCenter | Forms.TextFormatFlags.VerticalCenter | Forms.TextFormatFlags.NoPadding);
            }
        }

        protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
        {
            // основной текст и сочетание справа идут через этот метод; сочетание тусклее
            bool shortcut = e.Item is Forms.ToolStripMenuItem m && m.ShortcutKeyDisplayString == e.Text && e.Text.Length > 0;
            // стандартная раскладка игнорирует Padding и не центрирует сочетание — задаём прямоугольник сами
            var rect = new Rectangle(IconColumn, 0, e.Item.Width - IconColumn - 12, e.Item.Height);
            var align = shortcut ? Forms.TextFormatFlags.Right : Forms.TextFormatFlags.Left;
            Forms.TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, rect, shortcut ? _p.TextDim : _p.Text,
                align | Forms.TextFormatFlags.VerticalCenter | Forms.TextFormatFlags.NoPadding | Forms.TextFormatFlags.NoPrefix);
        }

        protected override void OnRenderSeparator(Forms.ToolStripSeparatorRenderEventArgs e)
        {
            using var pen = new Pen(_p.Separator);
            int y = e.Item.Height / 2;
            e.Graphics.DrawLine(pen, 4, y, e.Item.Width - 4, y);
        }

        private static System.Drawing.Drawing2D.GraphicsPath Rounded(Rectangle r, int radius)
        {
            int d = radius * 2;
            var p = new System.Drawing.Drawing2D.GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }
}
