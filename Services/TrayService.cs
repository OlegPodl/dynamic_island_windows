using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using DynamicIsland.Core;
using Forms = System.Windows.Forms;

namespace DynamicIsland.Services;

internal sealed class TrayService : IDisposable
{
    private readonly Forms.NotifyIcon _icon;

    public TrayService(App app)
    {
        var menu = new Forms.ContextMenuStrip();
        var toggle = new Forms.ToolStripMenuItem(app.Pill.MenuText, null, (_, _) => app.TogglePill());
        app.Pill.Changed += _ => toggle.Text = app.Pill.MenuText;
        // Сочетание справа от пункта; читаем при открытии меню — без подписок и таймеров
        menu.Opening += (_, _) => toggle.ShortcutKeyDisplayString = app.CurrentHotkey?.ToString() ?? "";
        toggle.Tag = "";
        menu.Items.Add(toggle);
        menu.Items.Add("Настройки", null, (_, _) => app.OpenSettings()).Tag = "";
        // TV-61: как Win+Shift+S. Сначала закрыть меню, вырезку — следующим сообщением, чтобы меню не попало в кадр
        menu.Items.Add("Скриншот области", null, (_, _) =>
        {
            menu.Close();
            menu.BeginInvoke(() => ScreenClip.Start());
        }).Tag = ""; // Cut
        menu.Items.Add("Тестовое уведомление", null, (_, _) => app.ShowTestNotification()).Tag = "";
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => app.ExitApp()).Tag = "";
        TrayMenuStyle.Apply(menu);

        _icon = new Forms.NotifyIcon
        {
            Icon = CreateIcon(),
            // Стендовый режим виден в подсказке значка: иначе забытая переменная молча отключит хоткей и автозапуск
            Text = BenchMode.IsOn ? "Dynamic Island — стендовый режим" : "Dynamic Island",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => app.OpenSettings();
    }

    /// <summary>Рисуем маленькую пилюлю, чтобы не таскать .ico файл.</summary>
    private static Icon CreateIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var path = new GraphicsPath();
            path.AddArc(2, 10, 12, 12, 90, 180);
            path.AddArc(18, 10, 12, 12, 270, 180);
            path.CloseFigure();
            using var fill = new SolidBrush(Color.FromArgb(25, 25, 25));
            using var pen = new Pen(Color.White, 2f);
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
