using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace ContextEncDec;

/// <summary>レンジ復号器(仕様書 6.4 節)。接続の部品が使う。利用者は直接使わない。</summary>
public ref struct RangeDecoder : IContextCoder
{
    private const int MaxOverrun = 7;            // 正しい入力で、終わりを越えて読むバイト数の最大

    private ref byte _next;
    private int _left;                           // 今の領域の残り
    private int _overrun;                        // 終わりを越えて、0 とみなした数
    private long _shifts;
    private readonly long _length;
    private readonly ReadOnlySequence<byte> _source;     // 分かれた入力のときだけ使う
    private SequencePosition _nextSegment;
    private ulong _code, _range;
    private long _budget;
    private int _depth;

    /// <summary>続いた領域から読む。後ろに別のデータが続いていてもよい。</summary>
    public RangeDecoder(ReadOnlySpan<byte> source, ContextLimits limits = default)
    {
        _next = ref MemoryMarshal.GetReference(source);
        _left = source.Length;
        _length = source.Length;
        _budget = limits.MaxDecodedBytes;
        _depth = limits.MaxDepth;
        _range = ulong.MaxValue;
        _code = (ulong)ReadWord() << 32;
        _code |= ReadWord();
    }

    /// <summary>分かれた領域から読む。境目をまたぐ所だけを 1 バイトずつ読み、全体の写しは作らない。</summary>
    public RangeDecoder(in ReadOnlySequence<byte> source, ContextLimits limits = default)
    {
        _source = source;
        _nextSegment = source.Start;                     // 最初の領域も、足りなくなった所で借りる
        _length = source.Length;
        _budget = limits.MaxDecodedBytes;
        _depth = limits.MaxDepth;
        _range = ulong.MaxValue;
        _code = (ulong)ReadWord() << 32;
        _code |= ReadWord();
    }

    /// <inheritdoc/>
    public static bool IsDecoding => true;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Bit(int bit, ref BitModel m)
    {
        ulong bound = (_range >> 16) * m.P0;
        if (_code < bound) { Narrow(0, bound); bit = 0; }
        else { Narrow(bound, _range - bound); bit = 1; }
        Tables.Learn(ref m, bit);
        return bit;
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Symbol(int symbol, ref Cdf16 m)
    {
        var raw = Tables.Load(ref m);
        var c = Tables.Cumulative(raw);
        var bounds = Tables.Bounds(c);
        ulong r = _range >> 15;
        short q = (short)Math.Min(_code / r, 32767);
        // 境目の最大は 32764 なので、符号つきで比べてよい。最後の 1 個は累積値ではないので除く。
        symbol = BitOperations.PopCount(Vector256.LessThanOrEqual(bounds.AsInt16(), Vector256.Create(q)).ExtractMostSignificantBits() & 0x7FFF);
        Unsafe.SkipInit(out Cdf16 stored);
        ref ushort f = ref Cdf16.First(ref stored);
        bounds.StoreUnsafe(ref f);
        ulong lo = symbol == 0 ? 0 : r * Unsafe.Add(ref f, symbol - 1);
        ulong hi = symbol == 15 ? _range : r * Unsafe.Add(ref f, symbol);
        Narrow(lo, hi - lo);
        Tables.Learn(ref m, raw, c, symbol);
        return symbol;
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint Raw(uint value, int bits)
    {
        if ((uint)bits > 32) Throw.BadCall(true, "Raw のビット数が範囲外です。");
        if (bits > 16) { uint high = RawPart(bits - 16); return high << 16 | RawPart(16); }
        return bits > 0 ? RawPart(bits) : 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private uint RawPart(int bits)
    {
        ulong r = _range >> bits;
        ulong v = Math.Min(_code / r, (1UL << bits) - 1);
        Narrow(r * v, r);
        return (uint)v;
    }

    /// <inheritdoc/>
    public uint Uniform(uint value, uint n)
    {
        if (n - 1 >= int.MaxValue) Throw.BadCall(true, "Uniform の範囲が 1〜2^31−1 でありません。");
        if (n == 1) return 0;
        ulong r = _range / n;
        value = (uint)Math.Min(_code / r, n - 1);
        Narrow(r * value, r);
        return value;
    }

    /// <inheritdoc/>
    public int Counted(int value, CountTable table)
    {
        ulong total = (ulong)table.Total;
        if (total == 0) Throw.BadCall(true, "回数の合計が 0 です。");
        ulong r = _range / total;
        value = table.Find((long)Math.Min(_code / r, total - 1));
        Narrow(r * (ulong)table.Before(value), r * (ulong)table.CountOf(value));
        return value;
    }

    /// <inheritdoc/>
    public void Reserve(long count, int bytesPerItem)
    {
        int size = Math.Max(1, bytesPerItem);
        if ((ulong)count > (ulong)(_budget / size)) Throw.TooLarge();
        _budget -= count * size;
    }

    /// <inheritdoc/>
    public void ReserveBytes(long bytes)
    {
        if ((ulong)bytes > (ulong)_budget) Throw.TooLarge();
        _budget -= bytes;
    }

    /// <inheritdoc/>
    public void Enter()
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        if (--_depth < 0) Throw.TooDeep(true);
    }

    /// <inheritdoc/>
    public void Exit() => _depth++;

    /// <summary>読み終える。入力が足りなかったら例外にする。</summary>
    /// <returns>使ったバイト数。後ろに別のデータが続くなら、その先頭の位置になる。</returns>
    public readonly long Finish()
    {
        long used = _shifts * 4 + Tables.TailBytes(_range);
        if (used > _length) Throw.Truncated();
        return used;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Narrow(ulong offset, ulong width)
    {
        _code -= offset;
        _range = width;
        if (width < 1UL << 32)
        {
            _code = _code << 32 | ReadWord();
            _range = width << 32;
            _shifts++;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private uint ReadWord()
    {
        if (_left < 4) return ReadWordSlow();
        uint word = Unsafe.ReadUnaligned<uint>(ref _next);
        _next = ref Unsafe.Add(ref _next, 4);
        _left -= 4;
        return BigEndian.Swap(word);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private uint ReadWordSlow()
    {
        uint word = 0;
        for (int i = 0; i < 4; i++)
        {
            while (_left == 0 && _source.TryGet(ref _nextSegment, out var segment))      // 空の領域は飛ばす
            {
                _next = ref MemoryMarshal.GetReference(segment.Span);
                _left = segment.Length;
            }
            word <<= 8;
            if (_left > 0)
            {
                word |= _next;
                _next = ref Unsafe.Add(ref _next, 1);
                _left--;
            }
            else if (++_overrun > MaxOverrun) Throw.Truncated();
        }
        return word;
    }
}
