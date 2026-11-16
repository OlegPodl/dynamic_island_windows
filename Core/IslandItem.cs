using System;
using System.Windows.Media;

namespace DynamicIsland.Core;

/// <summary>Важность события: выше — показывается раньше и не глохнет в «не беспокоить».</summary>
public enum IslandPriority
{
    /// <summary>Фоновые мелочи (смена трека).</summary>
    Low = 0,
    Normal = 1,
    /// <summary>Пробивается даже сквозь полноэкранное приложение.</summary>
    High = 2,
}

/// <summary>Одно событие, которое показывает пилюля.</summary>
public sealed class IslandItem
{
    public IslandPriority Priority { get; init; } = IslandPriority.Normal;

    public string? AppName { get; init; }
    public string Title { get; init; } = "";
    public string? Body { get; init; }

    /// <summary>Картинка (иконка приложения, обложка). Если создаётся не в UI-потоке, её нужно Freeze().</summary>
    public ImageSource? Icon { get; init; }

    /// <summary>Символ из Segoe Fluent Icons, если картинки нет.</summary>
    public string? Glyph { get; init; }

    /// <summary>Путь, URI или команда, которая откроется по клику.</summary>
    public string? LaunchTarget { get; init; }

    /// <summary>Своё действие по клику; важнее, чем LaunchTarget.</summary>
    public Action? OnClick { get; init; }

    /// <summary>Сколько показывать; null — значение из настроек.</summary>
    public TimeSpan? Duration { get; init; }
}
