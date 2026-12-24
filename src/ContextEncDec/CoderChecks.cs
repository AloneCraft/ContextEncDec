using System.Runtime.CompilerServices;

namespace ContextEncDec;

/// <summary>書く前の検査。符号化と大きさの測定で、同じ値を同じ理由で断る。</summary>
internal static class CoderChecks
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Bit(int bit)
    {
        if ((uint)bit > 1) Throw.BadCall(false, "Bit に書けるのは 0 と 1 だけです。");
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Symbol(int symbol)
    {
        if ((uint)symbol > 15) Throw.BadCall(false, "Symbol に書けるのは 0〜15 だけです。");
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Raw(uint value, int bits)
    {
        if ((uint)bits > 32 || (ulong)value >> bits != 0) Throw.BadCall(false, "Raw のビット数が 0〜32 でないか、値がそのビット数に収まりません。");
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Uniform(uint value, uint n)
    {
        if (value >= n || n > int.MaxValue) Throw.BadCall(false, "Uniform の値が範囲外か、範囲が 1〜2^31−1 でありません。");
    }

    public static void Counted(int value, CountTable table)
    {
        if (table.CountOf(value) == 0) Throw.BadCall(false, "回数が 0 の番号は書けません。");
    }
}
