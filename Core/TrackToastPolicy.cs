namespace DynamicIsland.Core;

/// <summary>TV-169: уведомление «играет новый трек». В полноэкранном (пилюля спрятана автоматически) — только если включено в настройках.</summary>
public static class TrackToastPolicy
{
    public static bool ShouldShow(bool newTrack, bool expanded, bool hiddenByFullscreen, bool enabledInFullscreen) =>
        newTrack && !expanded && (!hiddenByFullscreen || enabledInFullscreen);
}
