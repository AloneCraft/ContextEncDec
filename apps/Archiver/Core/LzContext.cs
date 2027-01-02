using System.Numerics;
using System.Runtime.CompilerServices;

namespace ContextEncDec.Archiver;

/// <summary>表の並び。書く側の見積もり(<see cref="Parser"/>)と、<see cref="LzContext"/> で共有する。</summary>
internal static class Layout
{
    public const int States = 12, Places = 4;
    public const int IsMatch = 0, IsRep = IsMatch + States * Places, IsRep0 = IsRep + States, IsRep1 = IsRep0 + States, IsRep2 = IsRep1 + States;
    public const int Rep0Long = IsRep2 + States, Slot = Rep0Long + States * Places, Special = Slot + 4 * 64, Align = Special + 128;
    public const int MatchLength = Align + 16, LengthSize = 2 + Places * 16 + 256, RepLength = MatchLength + LengthSize, Literal = RepLength + LengthSize;

    public static int AfterLiteral(int s) => s < 4 ? 0 : s < 10 ? s - 3 : s - 6;
    public static int AfterMatch(int s) => s < 7 ? 7 : 10;
    public static int AfterRep(int s) => s < 7 ? 8 : 11;
    public static int AfterShort(int s) => s < 7 ? 9 : 11;
}

/// <summary>種類ごとの、手がかりの選び方。</summary>
/// <param name="PreviousBits">1 文字を書くとき、直前のバイトの上位何ビットを見るか。</param>
/// <param name="PlaceBits">位置の下位何ビットを見るか。バイナリは、4 バイト単位の並びが多い。</param>
internal readonly record struct Tuning(int PreviousBits, int PlaceBits);

/// <summary>
/// 前に出た並びを「距離と長さ」で、残りを 1 文字ずつ書く。7z(LZMA)と同じ考え方で、展開が速い。
/// </summary>
internal sealed class LzContext : ContextModel<byte[]>
{
    public const int MaxBytes = 1 << 26;

    private readonly Tuning _tuning;
    private readonly IntModel _length;
    private readonly FlagModel _bits;
    private readonly Action<int>? _advance;
    private readonly bool _ahead;
    private Parser? _shadow;                                     // 見積もり用の表だけを動かすとき

    /// <param name="tuning">手がかりの選び方。</param>
    /// <param name="advance">書く側で、進んだバイト数を受け取る。</param>
    /// <param name="ahead">書く側で、並びを探す仕事を別のスレッドに任せる。結果は変わらない。</param>
    public LzContext(Tuning tuning, Action<int>? advance = null, bool ahead = false)
    {
        (_advance, _ahead) = (advance, ahead);
        _tuning = tuning;
        _length = Integer();
        _bits = Flag(FlagCount(tuning));
    }

    public static int FlagCount(Tuning t) => Layout.Literal + (0x300 << t.PreviousBits);

    public override byte[] Code<TC>(ref TC c, byte[] v)
    {
        ulong size = _length.Code(ref c, (ulong)v.Length);
        if (size > MaxBytes) throw new InvalidDataException("塊が大きすぎます。");
        c.ReserveBytes((long)size);
        int length = (int)size;
        byte[] data = TC.IsDecoding ? GC.AllocateUninitializedArray<byte>(length) : v;
        using var parser = TC.IsDecoding ? null : new Parser(data, _tuning, this, _advance, _ahead);

        var s = new LzState();
        for (int at = 0; at < length;) at += Token(ref c, data, at, ref s, TC.IsDecoding ? default : parser!.Next());
        return data;
    }

    /// <summary>見積もり用の表を、実際に書くときと同じ手順で進める。</summary>
    public void Learn(Parser parser, byte[] data, int at, ref LzState s, Token token)
    {
        _shadow = parser;
        var c = new ShadowCoder();
        Token(ref c, data, at, ref s, token);
        _shadow = null;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int Bit<TC>(ref TC c, int table, int bit) where TC : struct, IContextCoder, allows ref struct
    {
        if (typeof(TC) == typeof(ShadowCoder)) { _shadow!.Learn(table, bit); return bit; }
        return _bits.Code(ref c, bit != 0, table) ? 1 : 0;
    }

    /// <summary>1 つの文字か、1 つの並びを書く。進んだバイト数を返す。</summary>
    private int Token<TC>(ref TC c, byte[] data, int at, ref LzState s, Token t) where TC : struct, IContextCoder, allows ref struct
    {
        int state = s.State, place = at & (1 << _tuning.PlaceBits) - 1;
        if (Bit(ref c, Layout.IsMatch + state * Layout.Places + place, t.Length == 1 && t.From < 0 ? 0 : 1) == 0)
        {
            Literal(ref c, data, at, s);
            s.State = Layout.AfterLiteral(state);
            return 1;
        }

        int length;
        if (Bit(ref c, Layout.IsRep + state, t.From < 4 ? 1 : 0) == 0)
        {
            length = Length(ref c, Layout.MatchLength, place, t.Length);
            int distance = Distance(ref c, length, t.From - 4);
            (s.Rep3, s.Rep2, s.Rep1, s.Rep0) = (s.Rep2, s.Rep1, s.Rep0, distance);
            s.State = Layout.AfterMatch(state);
        }
        else
        {
            if (Bit(ref c, Layout.IsRep0 + state, t.From == 0 ? 0 : 1) == 0)
            {
                if (Bit(ref c, Layout.Rep0Long + state * Layout.Places + place, t.Length == 1 ? 0 : 1) == 0)
                {
                    s.State = Layout.AfterShort(state);
                    if (TC.IsDecoding) Copy(data, at, s.Rep0, 1);
                    return 1;
                }
            }
            else if (Bit(ref c, Layout.IsRep1 + state, t.From == 1 ? 0 : 1) == 0) (s.Rep0, s.Rep1) = (s.Rep1, s.Rep0);
            else if (Bit(ref c, Layout.IsRep2 + state, t.From == 2 ? 0 : 1) == 0) (s.Rep0, s.Rep1, s.Rep2) = (s.Rep2, s.Rep0, s.Rep1);
            else (s.Rep0, s.Rep1, s.Rep2, s.Rep3) = (s.Rep3, s.Rep0, s.Rep1, s.Rep2);
            length = Length(ref c, Layout.RepLength, place, t.Length);
            s.State = Layout.AfterRep(state);
        }
        if (TC.IsDecoding) Copy(data, at, s.Rep0, length);
        return length;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Literal<TC>(ref TC c, byte[] data, int at, in LzState s) where TC : struct, IContextCoder, allows ref struct
    {
        int table = LiteralTable(_tuning, data, at), value = TC.IsDecoding ? 0 : data[at] | 256, m = 1;
        if (s.State >= 7)
        {
            // 並びが切れた直後は、続いていたら出たはずの文字も手がかりにする。
            if (s.Rep0 >= at) throw new InvalidDataException("距離が範囲外です。");
            int expected = data[at - s.Rep0 - 1];
            for (int k = 7; k >= 0; k--)
            {
                int guess = expected >> k & 1, bit = Bit(ref c, table + ((1 + guess) << 8) + m, value >> k & 1);
                m = m << 1 | bit;
                if (bit != guess) break;
            }
        }
        while (m < 256) m = m << 1 | Bit(ref c, table + m, value >> 7 - BitOperations.Log2((uint)m) & 1);
        if (TC.IsDecoding) data[at] = (byte)m;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int LiteralTable(Tuning t, byte[] data, int at)
    {
        int previous = at == 0 ? 0 : data[at - 1];
        return Layout.Literal + 0x300 * (previous >> 8 - t.PreviousBits);
    }

    private int Tree<TC>(ref TC c, int table, int bits, int value) where TC : struct, IContextCoder, allows ref struct
    {
        int m = 1;
        for (int k = bits - 1; k >= 0; k--) m = m << 1 | Bit(ref c, table + m, value >> k & 1);
        return m - (1 << bits);
    }

    private int TreeUp<TC>(ref TC c, int table, int bits, int value) where TC : struct, IContextCoder, allows ref struct
    {
        int m = 1, result = 0;
        for (int k = 0; k < bits; k++)
        {
            int bit = Bit(ref c, table + m, value >> k & 1);
            m = m << 1 | bit;
            result |= bit << k;
        }
        return result;
    }

    private int Length<TC>(ref TC c, int table, int place, int length) where TC : struct, IContextCoder, allows ref struct
    {
        int n = length - 2, trees = table + 2 + place * 16;
        if (Bit(ref c, table, n < 8 ? 0 : 1) == 0) return 2 + Tree(ref c, trees, 3, n);
        if (Bit(ref c, table + 1, n < 16 ? 0 : 1) == 0) return 10 + Tree(ref c, trees + 8, 3, n - 8);
        return 18 + Tree(ref c, table + 2 + Layout.Places * 16, 8, n - 16);
    }

    private int Distance<TC>(ref TC c, int length, int distance) where TC : struct, IContextCoder, allows ref struct
    {
        int slot = Tree(ref c, Layout.Slot + Math.Min(length - 2, 3) * 64, 6, TC.IsDecoding ? 0 : SlotOf(distance));
        if (slot < 4) return slot;
        int bits = (slot >> 1) - 1, start = (2 | slot & 1) << bits, rest = distance - start;
        if (slot < 14) return start + TreeUp(ref c, Layout.Special + start - slot, bits, rest);
        if (slot >= 54) throw new InvalidDataException("距離が範囲外です。");
        uint high = (uint)rest >> 4;
        if (typeof(TC) != typeof(ShadowCoder)) high = c.Raw(high, bits - 4);
        return start + (int)(high << 4) + TreeUp(ref c, Layout.Align, 4, rest & 15);
    }

    public static int SlotOf(int distance)
    {
        if (distance < 4) return distance;
        int n = BitOperations.Log2((uint)distance);
        return n * 2 | distance >> n - 1 & 1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Copy(byte[] data, int at, int distance, int length)
    {
        if ((uint)distance >= (uint)at || length > data.Length - at) throw new InvalidDataException("距離か長さが範囲外です。");
        int from = at - distance - 1;
        if (distance + 1 >= length) data.AsSpan(from, length).CopyTo(data.AsSpan(at));
        else for (int i = 0; i < length; i++) data[at + i] = data[from + i];
    }
}

/// <summary>直前までの並びの種類と、最近使った 4 つの距離(− 1)。</summary>
internal struct LzState { public int State, Rep0, Rep1, Rep2, Rep3; }

/// <summary>書く単位。From は、−1 なら 1 文字、0〜3 なら最近の距離、4 以上なら距離 + 3。</summary>
internal readonly record struct Token(int Length, int From);

/// <summary>見積もり用の表を動かすだけの、書き先のない符号化器。</summary>
internal struct ShadowCoder : IContextCoder
{
    public static bool IsDecoding => false;
    public readonly int Bit(int bit, ref BitModel m) => bit;
    public readonly int Symbol(int symbol, ref Cdf16 m) => symbol;
    public readonly uint Raw(uint value, int bits) => value;
    public readonly uint Uniform(uint value, uint n) => value;
    public readonly int Counted(int value, CountTable table) => value;
    public readonly void Reserve(long count, int bytesPerItem) { }
    public readonly void ReserveBytes(long bytes) { }
    public readonly void Enter() { }
    public readonly void Exit() { }
}
