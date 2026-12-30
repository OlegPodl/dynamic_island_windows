namespace DynamicIsland.Core;

/// <summary>TV-169: уведомление «играет новый трек». В полноэкранном (пилюля спрятана автоматически) — только если включено в настройках.</summary>
public static class TrackToastPolicy
{
    public static bool ShouldShow(bool newTrack, bool expanded, bool hiddenByFullscreen, bool enabledInFullscreen) =>
        newTrack && !expanded && (!hiddenByFullscreen || enabledInFullscreen);
}

/// <summary>
/// TV-173: тост «новый трек» — только когда название+артист сменились на ДРУГИЕ непустые. Мигание снимка (null, пустое название,
/// пауза/возобновление, смена порядка сессий с тем же треком) сменой не считается: прежняя проверка по «предыдущий снимок null или ключ другой»
/// показывала тост каждые 3 с, пока медиа-снимок мигал.
/// </summary>
public sealed class TrackToastTracker
{
    private string? _title, _artist;

    /// <summary>Подряд пропущенных повторов того же трека (для журнала).</summary>
    public int Skipped { get; private set; }

    /// <summary>
    /// true — трек новый (показывать тост). Не играет или нет названия — false и состояние не трогаем.
    /// То же название с пустым артистом с одной из сторон — тот же трек (на старте приходят неполные свойства, потом полные);
    /// запоминается более полный вариант.
    /// </summary>
    public bool IsNew(string? title, string? artist, bool playing)
    {
        if (!playing || string.IsNullOrWhiteSpace(title)) return false;
        var t = title.Trim();
        var a = (artist ?? "").Trim();
        if (_title == t && (_artist == a || _artist!.Length == 0 || a.Length == 0))
        {
            if (_artist!.Length == 0) _artist = a; // дополнили артиста — запомнили
            Skipped++;
            return false;
        }
        _title = t;
        _artist = a;
        Skipped = 0;
        return true;
    }
}
