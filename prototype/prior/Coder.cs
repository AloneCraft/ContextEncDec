using System.Buffers;
using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace ContextEncDec;

/// <summary>圧縮語の出力先。32ビット語の追記と、最後の 0〜8 バイトの追記だけを持つ。</summary>
public interface IWordSink
{
    void WriteWord(uint bigEndianWord);
    void WriteTail(ulong topBytes, int count);
}

/// <summary>符号化器と復号器の共通契約。符号化時は渡した値を書いてそのまま返し、復号時は渡した値を無視して読んだ値を返す。</summary>
public interface IContextCoder
{
    static abstract bool IsDecoding { get; }
    int Bit(int bit, ref BitModel m);
    int Symbol(int symbol, ref Cdf16 m);
    uint Raw(uint value, int bits);
}

/// <summary>2 値の適応確率。P0 は 0 が出る確率(16 ビット)、N は学習回数。</summary>
public struct BitModel
{
    public ushort P0, N;
    public static BitModel Uniform => new() { P0 = 32768 };
}

/// <summary>最大 16 記号の適応累積分布。先頭 15 個が累積(15 ビット)、最後の 1 個が学習回数。</summary>
[InlineArray(16)]
public struct Cdf16
{
    private ushort _e0;
    public static Cdf16 Uniform(int symbols = 16)
    {
        Cdf16 c = default;
        for (int i = 0; i < 15; i++) c[i] = (ushort)(i + 1 >= symbols ? 32768 : (i + 1) * 32768 / symbols);
        return c;
    }
}

internal static class Tables
{
    // 学習回数 → 更新の強さ(シフト量)。1/(n+1.5) に近い形で弱くなる。
    // rate(n) = min(上限, floor(log2(n + 1)) + 1)。既定の上限 6 では n は 31 で止まる。
    public static readonly int Limit = int.Parse(Environment.GetEnvironmentVariable("CTX_LIMIT") ?? "6");
    public static readonly int MaxN = (1 << (Limit - 1)) - 1;
    public static ReadOnlySpan<byte> Rate => [1, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 4, 4, 4, 4, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 7];
    public static readonly Vector256<ushort> Ramp = Vector256.Create((ushort)4, 8, 12, 16, 20, 24, 28, 32, 36, 40, 44, 48, 52, 56, 60, 0);
    public static readonly Vector256<ushort> Index = Vector256.Create((ushort)0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15);
    public static readonly Vector256<ushort> CdfMask = Vector256.Create((ushort)0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0);

    public static readonly Vector256<ushort> One = Vector256.Create((ushort)0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Update(ref BitModel m, int bit)
    {
        int n = m.N, s = Unsafe.Add(ref MemoryMarshal.GetReference(Rate), n);
        int p = m.P0;
        m.P0 = (ushort)(bit == 0 ? p + ((65535 - p) >> s) : p - (p >> s));   // 1〜65534 に収まる
        if (n < MaxN) m.N = (ushort)(n + 1);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Update(ref Cdf16 m, Vector256<ushort> raw, Vector256<ushort> c, int symbol)
    {
        int n = raw.GetElement(15), s = Unsafe.Add(ref MemoryMarshal.GetReference(Rate), n);
        // i >= symbol の列は 32768 へ、それ以外は 0 へ近づける。
        var ge = Vector256.GreaterThanOrEqual(Index.AsInt16(), Vector256.Create((short)symbol)).AsUInt16();
        var up = Vector256.ShiftRightLogical(Vector256.Create((ushort)32768) - c, s) & ge;
        var down = Vector256.AndNot(Vector256.ShiftRightLogical(c, s), ge);
        // 最後の列は学習回数。1 回の書込みにまとめる(分けると次の読込みが待たされる)。
        (raw + (up & CdfMask) - down + (n < MaxN ? One : Vector256<ushort>.Zero)).StoreUnsafe(ref Unsafe.As<Cdf16, ushort>(ref m));
    }

    /// <summary>全記号に最低 4/32768 の幅を保証する。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector256<ushort> Floor(Vector256<ushort> c) => c - Vector256.ShiftRightLogical(c, 9) + Ramp;

    /// <summary>range だけから決まる終端バイト数。両側で同じ値になる。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int TailBytes(ulong range)
    {
        // 2^(64-8k) * 2 - 1 <= range を満たす最小の k
        int usable = BitOperations.Log2(range) - 1;          // 2B <= range となる B の指数の上限
        return usable < 0 ? 8 : (64 - usable + 7) / 8;
    }
}

public ref struct RangeEncoder<TSink> : IContextCoder where TSink : struct, IWordSink, allows ref struct
{
    public TSink Sink;
    private ulong _low, _range;
    private uint _cache, _carry;
    private int _pending;
    public static bool IsDecoding => false;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public RangeEncoder(TSink sink) { Sink = sink; _low = 0; _range = ulong.MaxValue; _cache = 0; _carry = 0; _pending = 0; }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Narrow(ulong offset, ulong range)
    {
        ulong low = _low + offset;
        _carry += low < offset ? 1u : 0u;
        _low = low; _range = range;
        if (range < 1UL << 32) Shift();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Shift()
    {
        uint top = (uint)(_low >> 32);
        if (_pending == 0 || top != uint.MaxValue || _carry != 0)
        {
            FlushPending();
            _cache = top; _pending = 1;
        }
        else _pending++;
        _low <<= 32; _range <<= 32; _carry = 0;
    }

    private void FlushPending()
    {
        if (_pending == 0) return;
        Sink.WriteWord(_cache + _carry);
        while (--_pending > 0) Sink.WriteWord(uint.MaxValue + _carry);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Bit(int bit, ref BitModel m)
    {
        ulong bound = (_range >> 16) * m.P0;
        if (bit == 0) Narrow(0, bound); else Narrow(bound, _range - bound);
        Tables.Update(ref m, bit);
        return bit;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Symbol(int symbol, ref Cdf16 m)
    {
        var raw = Vector256.LoadUnsafe(ref Unsafe.As<Cdf16, ushort>(ref m)); var c = raw & Tables.CdfMask;
        var f = Tables.Floor(c);
        Unsafe.SkipInit(out Cdf16 t);
        f.StoreUnsafe(ref Unsafe.As<Cdf16, ushort>(ref t));
        ulong r = _range >> 15;
        ulong lo = symbol == 0 ? 0 : r * Unsafe.Add(ref Unsafe.As<Cdf16, ushort>(ref t), symbol - 1);
        ulong hi = symbol == 15 ? _range : r * Unsafe.Add(ref Unsafe.As<Cdf16, ushort>(ref t), symbol);
        Narrow(lo, hi - lo);
        Tables.Update(ref m, raw, c, symbol);
        return symbol;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint Raw(uint value, int bits)
    {
        if (bits > 16) { RawStep(value >> 16, bits - 16); RawStep(value & 0xFFFF, 16); }
        else if (bits > 0) RawStep(value, bits);
        return value;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void RawStep(uint v, int bits) { ulong r = _range >> bits; Narrow(r * v, r); }

    /// <summary>最短のバイト数で閉じる。後ろに別のデータが続いてもよい。</summary>
    public void Finish()
    {
        int k = Tables.TailBytes(_range);
        ulong mask = k == 8 ? 0 : ulong.MaxValue >> (8 * k);
        ulong v = _low + mask;
        _carry += v < _low ? 1u : 0u;
        v &= ~mask;
        FlushPending();
        Sink.WriteTail(v, k);
    }
}

public ref struct RangeDecoder : IContextCoder
{
    private ref byte _next;
    private int _left, _shifts, _padding;
    private static void ThrowTruncated() => throw new InvalidDataException("圧縮データが途中で切れています。");
    private readonly long _length;
    private ReadOnlySequence<byte> _rest;
    private ulong _code, _range;
    public static bool IsDecoding => true;

    /// <summary>とびとびの領域から読む。領域をまたぐ語だけが遅い経路を通り、全体の写しは作らない。</summary>
    public RangeDecoder(in ReadOnlySequence<byte> source)
    {
        _next = ref MemoryMarshal.GetReference(source.FirstSpan);
        _left = source.FirstSpan.Length; _length = source.Length;
        _rest = source.Slice(_left);
        _range = ulong.MaxValue; _shifts = 0;
        _code = (ulong)ReadWord() << 32;
        _code |= ReadWord();
    }

    public RangeDecoder(ReadOnlySpan<byte> source)
    {
        _next = ref MemoryMarshal.GetReference(source);
        _left = source.Length; _length = source.Length;
        _range = ulong.MaxValue; _shifts = 0;
        _code = (ulong)ReadWord() << 32;
        _code |= ReadWord();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private uint ReadWord()
    {
        if (_left < 4) return ReadWordSlow();
        uint w = BinaryPrimitives.ReverseEndianness(Unsafe.ReadUnaligned<uint>(ref _next));
        _next = ref Unsafe.Add(ref _next, 4); _left -= 4;
        return w;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private uint ReadWordSlow()
    {
        uint w = 0;
        for (int i = 0; i < 4; i++)
        {
            w <<= 8;
            while (_left == 0 && !_rest.IsEmpty) { _next = ref MemoryMarshal.GetReference(_rest.FirstSpan); _left = _rest.FirstSpan.Length; _rest = _rest.Slice(_left); }
            if (_left > 0) { w |= _next; _next = ref Unsafe.Add(ref _next, 1); _left--; }
            else if (++_padding > 7) ThrowTruncated();      // 正しい入力の読み越しは 7 バイトまで
        }
        return w;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Narrow(ulong offset, ulong range)
    {
        _code -= offset; _range = range;
        if (range < 1UL << 32) { _code = (_code << 32) | ReadWord(); _range = range << 32; _shifts++; }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Bit(int _, ref BitModel m)
    {
        ulong bound = (_range >> 16) * m.P0;
        int bit;
        if (_code < bound) { Narrow(0, bound); bit = 0; } else { Narrow(bound, _range - bound); bit = 1; }
        Tables.Update(ref m, bit);
        return bit;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Symbol(int _, ref Cdf16 m)
    {
        var raw = Vector256.LoadUnsafe(ref Unsafe.As<Cdf16, ushort>(ref m)); var c = raw & Tables.CdfMask;
        var f = Tables.Floor(c);
        ulong r = _range >> 15;
        uint q = (uint)Math.Min(_code / r, 32767);
        var le = Vector256.LessThanOrEqual(f.AsInt16(), Vector256.Create((short)q));
        int s = BitOperations.PopCount(le.AsUInt16().ExtractMostSignificantBits() & 0x7FFF);
        Unsafe.SkipInit(out Cdf16 t);
        f.StoreUnsafe(ref Unsafe.As<Cdf16, ushort>(ref t));
        ulong lo = s == 0 ? 0 : r * Unsafe.Add(ref Unsafe.As<Cdf16, ushort>(ref t), s - 1);
        ulong hi = s == 15 ? _range : r * Unsafe.Add(ref Unsafe.As<Cdf16, ushort>(ref t), s);
        Narrow(lo, hi - lo);
        Tables.Update(ref m, raw, c, s);
        return s;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint Raw(uint _, int bits)
    {
        if (bits > 16) { uint h = RawStep(bits - 16); return (h << 16) | RawStep(16); }
        return bits > 0 ? RawStep(bits) : 0;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private uint RawStep(int bits)
    {
        ulong r = _range >> bits;
        ulong v = Math.Min(_code / r, (1UL << bits) - 1);
        Narrow(r * v, r);
        return (uint)v;
    }

    /// <summary>実際に使ったバイト数。後ろに続く別のデータの先頭位置になる。</summary>
    public long Finish()
    {
        long used = _shifts * 4L + Tables.TailBytes(_range);
        if (used > _length) throw new InvalidDataException("圧縮データが途中で切れています。");
        return used;
    }
}
