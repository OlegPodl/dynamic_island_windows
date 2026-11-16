using System.Runtime.InteropServices;

namespace DynamicIsland.Interop;

/// <summary>
/// Занят ли пользователь полноэкранным приложением (игра, видео, презентация).
/// Вопрос задаётся по требованию — когда пришло уведомление; таймеров и опроса нет.
/// </summary>
internal static class FullscreenState
{
    // QUERY_USER_NOTIFICATION_STATE: 1 — экран заблокирован/нет сессии, 2 — полноэкранное, 3 — Direct3D-полноэкранное,
    // 4 — режим презентации, 5 — можно беспокоить, 6 — тихие часы, 7 — приложение UWP.
    internal const int QUNS_BUSY = 2;
    internal const int QUNS_RUNNING_D3D_FULL_SCREEN = 3;
    internal const int QUNS_PRESENTATION_MODE = 4;

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);

    /// <summary>Какие состояния считаем «не беспокоить». Чистая функция — покрыта тестом.</summary>
    internal static bool IsBusyState(int state) =>
        state is QUNS_BUSY or QUNS_RUNNING_D3D_FULL_SCREEN or QUNS_PRESENTATION_MODE;

    /// <summary>true — сейчас полноэкранное приложение. При ошибке запроса — false (лучше показать лишнее, чем потерять).</summary>
    public static bool IsBusy()
    {
        try { return SHQueryUserNotificationState(out int s) == 0 && IsBusyState(s); }
        catch { return false; }
    }
}
