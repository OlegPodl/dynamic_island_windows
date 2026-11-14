using System;
using System.Collections.Generic;
using System.Diagnostics;
using DynamicIsland.Core;
using DynamicIsland.Interop;

namespace DynamicIsland.Services;

/// <summary>Открывает приложение по его AppUserModelId: ищет уже открытое окно, при необходимости запускает.</summary>
internal static class AppLauncher
{
    /// <param name="appId">AppUserModelId источника.</param>
    /// <param name="titleHint">Название трека или уведомления: помогает выбрать нужное окно браузера.</param>
    /// <param name="allowLaunch">
    /// Можно ли запускать приложение через shell:AppsFolder. Для уведомлений можно: их ID всегда соответствует ярлыку
    /// приложения. Для медиа нельзя: браузеры отдают туда хэш, и запуск открывает пустое окно.
    /// </param>
    public static void Open(string? appId, string? titleHint = null, bool allowLaunch = false)
    {
        if (string.IsNullOrWhiteSpace(appId)) return;

        try
        {
            // 1. Окно, у которого в свойствах записан этот AppUserModelId (браузеры, многие приложения)
            var hwnd = WindowFinder.FindByAppId(appId, titleHint);
            // 1б. Окно, в заголовке которого есть название трека (вкладка YouTube и т.п.)
            if (hwnd == IntPtr.Zero)
                hwnd = WindowFinder.FindByTitle(titleHint);
            if (hwnd != IntPtr.Zero)
            {
                Log.Write($"open '{appId}': window by id/title");
                Native.ActivateWindow(hwnd);
                return;
            }

            // 2. Процесс с похожим именем ("Telegram.TelegramDesktop" → Telegram, "Spotify.exe" → Spotify)
            string? exePath = null;
            foreach (var name in GuessProcessNames(appId))
            {
                foreach (var p in Process.GetProcessesByName(name))
                {
                    using (p)
                    {
                        if (p.MainWindowHandle != IntPtr.Zero && Native.IsVisible(p.MainWindowHandle))
                        {
                            Log.Write($"open '{appId}': window of process {name}");
                            Native.ActivateWindow(p.MainWindowHandle);
                            return;
                        }
                        try { exePath ??= p.MainModule?.FileName; } catch { }
                    }
                }
            }

            // 2б. Ярлык в меню «Пуск» с этим ID (Яндекс Музыка: ID ru.yandex.desktop.music, а процесс «Яндекс Музыка»)
            if (NotificationActivator.GetShortcutPaths(appId) is { } shortcut)
            {
                if (shortcut.Target != null && shortcut.Target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var p in Process.GetProcessesByName(System.IO.Path.GetFileNameWithoutExtension(shortcut.Target)))
                    {
                        using (p)
                        {
                            if (p.MainWindowHandle != IntPtr.Zero && Native.IsVisible(p.MainWindowHandle))
                            {
                                Log.Write($"open '{appId}': window of shortcut target");
                                Native.ActivateWindow(p.MainWindowHandle);
                                return;
                            }
                        }
                    }
                }
                // Окна нет (свёрнуто в трей) — запуск по ярлыку показывает уже открытое приложение
                Log.Write($"open '{appId}': shortcut {shortcut.Link}");
                Process.Start(new ProcessStartInfo(shortcut.Link) { UseShellExecute = true });
                return;
            }

            // 3. Процесс есть, но окно спрятано в трей: повторный запуск exe у таких приложений
            //    (Telegram, Discord) просто показывает уже открытое окно
            if (exePath != null)
            {
                Log.Write($"open '{appId}': relaunch {exePath}");
                Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true });
                return;
            }

            // 4. Запуск через список приложений оболочки
            if (allowLaunch || appId.Contains('!'))
            {
                Log.Write($"open '{appId}': shell:AppsFolder");
                Process.Start(new ProcessStartInfo("explorer.exe", $"shell:AppsFolder\\{appId}") { UseShellExecute = true });
                return;
            }

            Log.Write($"open '{appId}': nothing found");
        }
        catch (Exception ex)
        {
            Log.Write($"open '{appId}' failed: {ex.Message}");
        }
    }

    public static string GetFriendlyName(string appId)
    {
        if (string.IsNullOrEmpty(appId)) return "";

        // MSIX-приложения знают своё имя сами
        try
        {
            var info = global::Windows.ApplicationModel.AppInfo.GetFromAppUserModelId(appId);
            var name = info?.DisplayInfo?.DisplayName;
            if (!string.IsNullOrWhiteSpace(name))
                return name;
        }
        catch
        {
            // у обычных приложений этого нет
        }

        // Есть окно с таким ID — берём описание его exe ("Google Chrome", "Yandex" и т.д.)
        try
        {
            var hwnd = WindowFinder.FindByAppId(appId, null);
            if (hwnd != IntPtr.Zero)
            {
                using var p = Process.GetProcessById((int)WindowFinder.GetProcessId(hwnd));
                var desc = p.MainModule?.FileVersionInfo.FileDescription;
                if (!string.IsNullOrWhiteSpace(desc))
                    return desc;
            }
        }
        catch
        {
            // нет доступа к процессу
        }

        // Имя ярлыка в меню «Пуск» с этим ID (например, «Яндекс Музыка» для ru.yandex.desktop.music)
        try
        {
            var shortcutName = NotificationActivator.GetShortcutName(appId);
            if (!string.IsNullOrWhiteSpace(shortcutName))
                return shortcutName;
        }
        catch
        {
            // не критично
        }

        var guess = GuessProcessName(appId);
        if (IsHexHash(guess)) return "Браузер";

        return guess switch
        {
            var n when n.Equals("msedge", StringComparison.OrdinalIgnoreCase) => "Microsoft Edge",
            var n when n.Equals("chrome", StringComparison.OrdinalIgnoreCase) => "Google Chrome",
            var n when n.Equals("firefox", StringComparison.OrdinalIgnoreCase) => "Firefox",
            var n => n,
        };
    }

    /// <summary>"SpotifyAB.SpotifyMusic_xxx!Spotify" → "Spotify", "Spotify.exe" → "Spotify".</summary>
    private static string GuessProcessName(string appId)
    {
        var name = appId;
        int bang = name.LastIndexOf('!');
        if (bang >= 0) name = name[(bang + 1)..];
        int slash = name.LastIndexOf('\\');
        if (slash >= 0) name = name[(slash + 1)..];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return name;
    }

    /// <summary>Все правдоподобные имена процесса из AppUserModelId.</summary>
    private static IEnumerable<string> GuessProcessNames(string appId)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var main = GuessProcessName(appId);
        if (seen.Add(main)) yield return main;
        foreach (var part in appId.Split('.', '!', '_', '\\', ' '))
        {
            var p = part.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? part[..^4] : part;
            if (p.Length >= 3 && !IsHexHash(p) && seen.Add(p))
                yield return p;
        }
    }

    private static bool IsHexHash(string s)
    {
        if (s.Length < 12) return false;
        foreach (var c in s)
            if (!Uri.IsHexDigit(c)) return false;
        return true;
    }
}
