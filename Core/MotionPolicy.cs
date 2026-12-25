namespace DynamicIsland.Core;

/// <summary>Как двигается пилюля при смене размера: «пружина» по умолчанию, спокойный режим без отскока, без анимаций — сразу.</summary>
public readonly record struct Motion(int DurationMs, double BounceAmplitude)
{
    public bool Instant => DurationMs <= 0;
    public bool Bounces => BounceAmplitude > 0;
}

public static class MotionPolicy
{
    public const int NormalMs = 450;
    public const int CalmMs = 300;
    public const double NormalBounce = 0.3;

    /// <summary>windowsAnimations — системная настройка «Показывать анимации»; выключена — пилюля меняет размер мгновенно, что бы ни стояло в настройках.</summary>
    public static Motion For(bool calm, bool windowsAnimations)
    {
        if (!windowsAnimations) return new Motion(0, 0);
        return calm ? new Motion(CalmMs, 0) : new Motion(NormalMs, NormalBounce);
    }
}
