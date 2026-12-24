using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace ContextEncDec;

/// <summary>2 つの値(0 と 1)の出やすさを学ぶ表。4 バイト。</summary>
public struct BitModel
{
    internal ushort P0;      // 0 が出る確率(16 ビット)
    internal ushort N;       // 学習回数。31 で止まる

    /// <summary>0 と 1 が同じ出やすさの、学習前の表。</summary>
    public static BitModel Uniform => new() { P0 = 32768 };
}

/// <summary>16 種類までの記号の出やすさを学ぶ表。32 バイト。</summary>
public struct Cdf16
{
    // 先頭の 15 個が累積値(15 ビット)、最後の 1 個が学習回数。
#pragma warning disable CS0169, IDE0044, IDE0051 // Unsafe と SIMD でだけ読み書きする
    private Cells _cells;
    [InlineArray(16)]
    private struct Cells { private ushort _first; }
#pragma warning restore CS0169, IDE0044, IDE0051

    /// <summary>どの記号も同じ出やすさの、学習前の表。</summary>
    /// <param name="symbols">出る記号の種類の数(1〜16)。</param>
    public static Cdf16 Uniform(int symbols = 16)
    {
        if (symbols is < 1 or > 16) throw new ArgumentOutOfRangeException(nameof(symbols), symbols, "記号の種類は 1〜16 にしてください。");
        Cdf16 m = default;
        ref ushort c = ref First(ref m);
        for (int i = 0; i < 15; i++) Unsafe.Add(ref c, i) = (ushort)(i + 1 >= symbols ? 32768 : (i + 1) * 32768 / symbols);
        return m;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ref ushort First(ref Cdf16 m) => ref Unsafe.As<Cdf16, ushort>(ref m);
}

/// <summary>確率の計算と学習。仕様書 6.1、6.2 節の式そのもので、整数だけを使う。</summary>
internal static class Tables
{
    private const int MaxN = 31;

    // 学習回数 → 更新の強さ。min(6, floor(log2(n + 1)) + 1)。
    private static ReadOnlySpan<byte> Rate => [1, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 4, 4, 4, 4, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 6];

    private static readonly Vector256<ushort> s_ramp = Vector256.Create((ushort)4, 8, 12, 16, 20, 24, 28, 32, 36, 40, 44, 48, 52, 56, 60, 0);
    private static readonly Vector256<short> s_index = Vector256.Create((short)0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15);
    private static readonly Vector256<ushort> s_cdfMask = Vector256.Create(0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0);
    private static readonly Vector256<ushort> s_oneMore = Vector256.Create((ushort)0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Learn(ref BitModel m, int bit)
    {
        int n = m.N, p = m.P0, rate = Unsafe.Add(ref MemoryMarshal.GetReference(Rate), n);
        m.P0 = (ushort)(bit == 0 ? p + ((65535 - p) >> rate) : p - (p >> rate));
        if (n < MaxN) m.N = (ushort)(n + 1);
    }

    /// <summary>表の 16 個をまとめて読む。最後の 1 個は学習回数なので、累積値だけを使うときは <see cref="Cumulative"/> を通す。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector256<ushort> Load(ref Cdf16 m) => Vector256.LoadUnsafe(ref Cdf16.First(ref m));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector256<ushort> Cumulative(Vector256<ushort> raw) => raw & s_cdfMask;

    /// <summary>f[i] = c[i] − (c[i] >> 9) + 4 × (i + 1)。どの記号にも、32768 分の 3 以上の幅を残す。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector256<ushort> Bounds(Vector256<ushort> c) => c - Vector256.ShiftRightLogical(c, 9) + s_ramp;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Learn(ref Cdf16 m, Vector256<ushort> raw, Vector256<ushort> c, int symbol)
    {
        int n = raw.GetElement(15), rate = Unsafe.Add(ref MemoryMarshal.GetReference(Rate), n);
        // i ≥ symbol の累積値は 32768 へ、それ以外は 0 へ近づける。
        var atOrAfter = Vector256.GreaterThanOrEqual(s_index, Vector256.Create((short)symbol)).AsUInt16();
        var up = Vector256.ShiftRightLogical(Vector256.Create((ushort)32768) - c, rate) & atOrAfter & s_cdfMask;
        var down = Vector256.AndNot(Vector256.ShiftRightLogical(c, rate), atOrAfter);
        // 学習回数も同じ 1 回の書込みにまとめる。分けると、次の読込みが待たされる。
        (raw + up - down + (n < MaxN ? s_oneMore : Vector256<ushort>.Zero)).StoreUnsafe(ref Cdf16.First(ref m));
    }

    /// <summary>終わりのバイト数。range だけで決まるので、読む側も同じ値になる(6.3 節)。range は 2^32 以上。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int TailBytes(ulong range) => (64 - (BitOperations.Log2(range) - 1) + 7) / 8;
}
