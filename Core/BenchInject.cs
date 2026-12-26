using System;

namespace DynamicIsland.Core;

/// <summary>
/// TV-149: стендовый приём программных нажатий (qa проверяет Win и Alt+Tab без живой клавиатуры). Программный ввод пилюля обычно игнорирует
/// (иначе она ловила бы свои же «маски»); здесь он считается настоящим, только если выполнены ВСЕ условия сразу:
/// сборка Debug, стендовый запуск (DYNAMICISLAND_BENCH=1), явный флаг DYNAMICISLAND_BENCH_INJECT=1 и наша метка в dwExtraInfo.
/// В Release вызов не компилируется (#if DEBUG в службе), в помощнике (Program Files) этого кода нет вообще.
/// </summary>
public static class BenchInject
{
    public const string Variable = "DYNAMICISLAND_BENCH_INJECT";

    /// <summary>Метка qa в dwExtraInfo: ASCII «QABENCH1». Метки самой пилюли (маски 0xE8 и толчки) другие — они по-прежнему игнорируются.</summary>
    public const ulong QaMarker = 0x3148434E45424151UL;

    public static bool IsQaKey(bool injected, ulong extraInfo, bool benchOn, string? flag, bool debugBuild) =>
        debugBuild && benchOn && flag == "1" && injected && extraInfo == QaMarker;
}
