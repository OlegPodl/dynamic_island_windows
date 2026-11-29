using System;
using System.Threading;
using System.Threading.Tasks;
using DynamicIsland.Core;
using Windows.Devices.Geolocation;

namespace DynamicIsland.Services;

/// <summary>
/// Место из службы определения местоположения Windows (TV-67): один запрос, без подписки на PositionChanged.
/// Берём уже известную позицию не старше суток, если есть. Нет разрешения/выключено — null.
/// </summary>
public static class WindowsLocation
{
    public static async Task<GeoPoint?> GetAsync(CancellationToken ct)
    {
        var access = await Geolocator.RequestAccessAsync().AsTask(ct).ConfigureAwait(false);
        if (access != GeolocationAccessStatus.Allowed)
        {
            Log.Write($"weather: location {access}");
            return null;
        }
        var g = new Geolocator { DesiredAccuracy = PositionAccuracy.Default };
        var pos = await g.GetGeopositionAsync(WeatherCodes.LocationMaxAge, TimeSpan.FromSeconds(10)).AsTask(ct).ConfigureAwait(false);
        var p = pos.Coordinate.Point.Position;
        return GeoPoint.Rounded(p.Latitude, p.Longitude);
    }
}
