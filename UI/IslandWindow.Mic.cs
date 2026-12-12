using System.Windows;
using DynamicIsland.Services;

namespace DynamicIsland.UI;

// индикатор «микрофон выключен»: красный перечёркнутый микрофон в свёрнутой пилюле (обычной и с музыкой) и внизу хаба.
// Только по событию службы — без таймеров и анимаций; микрофон включён или устройства нет — значка нет.
public partial class IslandWindow
{
    private void AttachMic(SystemHudService hud)
    {
        hud.MicMuteChanged += SetMicOff;
        SetMicOff(hud.IsMicMuted);
    }

    private void SetMicOff(bool? muted)
    {
        var v = muted == true ? Visibility.Visible : Visibility.Collapsed;
        CompactMicOff.Visibility = v;
        MediaMicOff.Visibility = v;
        HubMicOff.Visibility = v;
    }
}
