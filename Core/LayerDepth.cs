namespace DynamicIsland.Core;

public enum DepthMove { None, Dive, Return }

/// <summary>Приём 6 (TV-134): хаб «отодвигается» назад при открытии подэкрана и возвращается при «Назад».</summary>
public static class LayerDepth
{
    /// <summary>Dive — из хаба в подэкран, Return — из подэкрана в хаб; всё остальное (свёрнутая пилюля, уведомления, хаб→хаб) без эффекта.</summary>
    public static DepthMove For(bool prevIsHub, bool prevIsSub, bool targetIsHub, bool targetIsSub)
    {
        if (prevIsHub && targetIsSub) return DepthMove.Dive;
        if (prevIsSub && targetIsHub) return DepthMove.Return;
        return DepthMove.None;
    }
}
