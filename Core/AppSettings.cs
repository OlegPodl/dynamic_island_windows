using System;
using System.IO;
using System.Text.Json;

namespace DynamicIsland.Core;

public sealed class AppSettings
{
    /// <summary>Непрозрачность фона пилюли, 0.2–1.0.</summary>
    public double Opacity { get; set; } = 0.92;

    /// <summary>Отступ от верхнего края экрана в DIP.</summary>
    public double TopOffset { get; set; } = 8;

    /// <summary>Сколько секунд показывать уведомление по умолчанию.</summary>
    public int NotificationSeconds { get; set; } = 5;

    public bool AutoStart { get; set; }

    /// <summary>Показывать уведомления других приложений.</summary>
    public bool ShowSystemNotifications { get; set; } = true;

    /// <summary>Цвет текста пилюли, например "#FFFFFF".</summary>
    public string TextColor { get; set; } = "#FFFFFF";

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DynamicIsland", "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch
        {
            // повреждённый файл — просто начинаем с настроек по умолчанию
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch
        {
            // не критично
        }
    }
}
