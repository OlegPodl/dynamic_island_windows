using System;

namespace DynamicIsland.Core;

/// <summary>Чистая геометрия миниатюр переключателя окон (TV-137): вписать в рамку и решить, показывать ли.</summary>
public static class SwitcherThumbs
{
    /// <summary>Миниатюра нужна только окну, которое не свёрнуто: у свёрнутого DWM отдаёт пустышку — остаётся иконка.</summary>
    public static bool WantsThumb(bool minimized) => !minimized;

    /// <summary>Значок программы (TV-143): у окон от администратора не берём — сообщение в чужой повышенный процесс всё равно не пройдёт, а файл не трогаем.</summary>
    public static bool WantsIcon(bool elevated) => !elevated;

    /// <summary>Вписать источник w×h в рамку boxW×boxH с сохранением пропорций, по центру. Нулевой размер — null (оставляем иконку).</summary>
    public static (double X, double Y, double W, double H)? Fit(int srcW, int srcH, double boxW, double boxH)
    {
        if (srcW <= 0 || srcH <= 0 || boxW <= 0 || boxH <= 0) return null;
        double k = Math.Min(boxW / srcW, boxH / srcH);
        double w = Math.Max(1, srcW * k), h = Math.Max(1, srcH * k);
        return ((boxW - w) / 2, (boxH - h) / 2, w, h);
    }

    /// <summary>DWM не обрезает миниатюру по прокрутке, поэтому показываем её только когда рамка целиком внутри видимой области списка.</summary>
    public static bool FullyVisible(double top, double bottom, double viewTop, double viewBottom) =>
        top >= viewTop - 0.5 && bottom <= viewBottom + 0.5;
}
