namespace DynamicIsland.Core;

/// <summary>Подписи плиток Wi-Fi/Bluetooth в хабе (TV-138): чистые функции, без UI.</summary>
public static class RadioView
{
    public static string Name(RadioKind kind) => kind == RadioKind.WiFi ? "Wi-Fi" : "Bluetooth";

    /// <summary>Плитка видна, только если радио в системе есть.</summary>
    public static bool Visible(RadioState s) => s.Present;

    /// <summary>Строка под значком: «Wi-Fi · вкл» / «· выкл» / «· недоступно».</summary>
    public static string Label(RadioKind kind, RadioState s) =>
        Name(kind) + " · " + (!s.Available ? "недоступно" : s.On ? "вкл" : "выкл");

    /// <summary>Подсказка и имя для скринридера: что будет по нажатию.</summary>
    public static string Hint(RadioKind kind, RadioState s) =>
        !s.Available ? Name(kind) + ": управление недоступно"
        : s.On ? Name(kind) + ": включено, нажмите, чтобы выключить"
        : Name(kind) + ": выключено, нажмите, чтобы включить";
}
