using System;

namespace DynamicIsland.Core;

/// <summary>Связь медиа-сессии SMTC с exe окна: AppId бывает «chrome.exe», «Spotify.exe» или «Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic».</summary>
public static class ScreenTimePlayers
{
    /// <summary>true — приложение медиа-сессии (appId) и процесс exe — одно и то же приложение.</summary>
    public static bool Matches(string? exeName, string? appId)
    {
        if (string.IsNullOrWhiteSpace(exeName) || string.IsNullOrWhiteSpace(appId)) return false;
        var exe = exeName.Trim();
        if (exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe = exe[..^4];
        if (exe.Length < 3) return false; // слишком короткое имя совпало бы с чем угодно
        var id = appId.Trim();
        if (id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) id = id[..^4];
        return id.Contains(exe, StringComparison.OrdinalIgnoreCase);
    }
}
