namespace DynamicIsland.Core;

/// <summary>Когда обложка «переезжает» между свёрнутой пилюлей и плеером хаба (TV-134, приём 4).</summary>
public static class CoverMorph
{
    /// <summary>
    /// Только если играет музыка с обложкой, плеер хаба на виду (его нет под PiP и на странице уведомлений) и анимации разрешены.
    /// Иначе обложка просто появляется вместе со слоем, как раньше.
    /// </summary>
    public static bool ShouldRun(bool musicPlaying, bool hasCover, bool hubPlayerVisible, Motion motion) =>
        musicPlaying && hasCover && hubPlayerVisible && !motion.Instant;
}
