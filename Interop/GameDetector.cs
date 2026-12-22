using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using DynamicIsland.Core;

namespace DynamicIsland.Interop;

/// <summary>
/// Игра ли процесс на полноэкранном окне. Ответ запоминается для последнего pid: модули процесса перечисляются
/// один раз, а не на каждом замере (минимум CPU). Вызывается только из UI-потока.
/// </summary>
internal static class GameDetector
{
    private static int _pid;
    private static bool _d3d, _isGame;

    public static bool IsGame(int state, int pid)
    {
        if (pid <= 0) return false;
        bool d3d = state == FullscreenRules.D3DFullScreen;
        if (pid == _pid && d3d == _d3d) return _isGame;
        _isGame = Detect(state, pid);
        _pid = pid; _d3d = d3d;
        return _isGame;
    }

    private static bool Detect(int state, int pid)
    {
        bool r = false;
        try
        {
            using var p = Process.GetProcessById(pid);
            string? exe = null;
            exe = FullscreenState.ImagePath(pid); // путь от ядра, не из PEB (TV-113)
            r = GameRules.IsGame(state, exe, () =>
            {
                try { return p.Modules.Cast<ProcessModule>().Select(m => m.ModuleName).ToList(); } catch { return null; }
            });
        }
        catch { }
        return r;
    }
}
