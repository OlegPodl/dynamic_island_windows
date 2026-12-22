using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DynamicIsland.Core;

/// <summary>
/// Игра ли процесс на полноэкранном окне (TV-111). Скрытие пилюли это не меняет: игровая сессия («Игра 1:20»)
/// стартует только для игры, а видео, браузер, IDE и презентация на весь экран игрой не считаются.
/// Чистые правила; модули процесса перечисляются лениво и только если по имени и пути ответ не нашёлся.
/// </summary>
public static class GameRules
{
    /// <summary>Имена exe, которые бывают на весь экран, но играми не являются (без .exe, без регистра).</summary>
    private static readonly HashSet<string> NotGames = new(StringComparer.OrdinalIgnoreCase)
    {
        "vlc", "mpc-hc", "mpc-hc64", "mpc-be", "mpc-be64", "potplayermini", "potplayermini64", "potplayer", "kmplayer", "wmplayer",
        "video.ui", "microsoft.media.player", "mpv", "smplayer", "gom", "gomplayer", "jellyfin", "plex", "kodi",
        "zoom", "teams", "ms-teams", "slack", "skype", "webex", "mstsc", "msrdc", "anydesk", "teamviewer", "parsecd",
        "powerpnt", "winword", "excel", "acrord32", "acrobat", "foxitreader", "code", "devenv", "rider64", "idea64", "pycharm64", "webstorm64",
        "explorer", "obs64", "obs32", "telegram", "discord", "spotify", "notion",
    };

    /// <summary>Каталоги игровых лаунчеров (фрагменты пути).</summary>
    private static readonly string[] LauncherDirs =
    {
        @"\steamapps\common\", @"\epic games\", @"\gog galaxy\games\", @"\gog games\", @"\riot games\", @"\battle.net\",
        @"\ubisoft game launcher\games\", @"\ubisoft\ubisoft game launcher\games\", @"\ea games\", @"\electronic arts\", @"\xboxgames\",
        @"\rockstar games\", @"\origin games\",
    };

    /// <summary>Модули, которые есть почти у любого приложения на Chromium/Electron: ни d3d12, ни vulkan рядом с ними игрой не делают.</summary>
    private static readonly string[] ChromiumModules = { "libegl.dll", "libglesv2.dll", "chrome_elf.dll", "ffmpeg.dll", "electron.exe" };

    /// <summary>Модули игровых движков и магазинных SDK: сами по себе признак игры.</summary>
    private static readonly string[] GameMarkers =
    {
        "steam_api.dll", "steam_api64.dll", "eossdk-win64-shipping.dll", "eossdk-win32-shipping.dll",
        "unityplayer.dll", "gameassembly.dll", "galaxy64.dll", "galaxy.dll", "eosovh-win64-shipping.dll", "discord-rpc.dll",
    };

    /// <summary>
    /// state — ответ SHQueryUserNotificationState (3 = Direct3D-полноэкранный: игра); exePath — полный путь процесса (null, если не открылся);
    /// modules — имена загруженных модулей; зовётся, только когда имени и пути не хватило.
    /// </summary>
    public static bool IsGame(int state, string? exePath, Func<IEnumerable<string>?> modules)
    {
        var name = ExeName(exePath);
        if (name != null && (NotGames.Contains(name) || BrowserList.IsBrowser(name))) return false;
        if (state == FullscreenRules.D3DFullScreen) return true;
        if (exePath != null)
        {
            var p = exePath.Replace('/', '\\').ToLowerInvariant();
            if (LauncherDirs.Any(d => p.Contains(d))) return true;
            if (p.EndsWith("-win64-shipping.exe") || p.EndsWith("-wingdk-shipping.exe")) return true; // Unreal Engine
        }
        IEnumerable<string>? mods;
        try { mods = modules(); } catch { return false; }
        if (mods == null) return false;
        var set = new HashSet<string>(mods.Select(m => Path.GetFileName(m).ToLowerInvariant()));
        if (GameMarkers.Any(set.Contains)) return true;
        if (ChromiumModules.Any(set.Contains)) return false;
        return set.Contains("vulkan-1.dll") || set.Contains("d3d12.dll");
    }

    private static string? ExeName(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try { return Path.GetFileNameWithoutExtension(path.Trim()); } catch { return null; }
    }
}
