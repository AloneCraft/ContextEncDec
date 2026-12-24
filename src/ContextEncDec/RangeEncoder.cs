using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace ContextEncDec;

/// <summary>
/// 64 ビット幅のレンジ符号化器(仕様書 6 章)。接続の部品が使う。利用者は直接使わない。
/// </summary>
/// <typeparam name="TSink">書込み先。</typeparam>
public ref struct RangeEncoder<TSink> : IContextCoder where TSink : struct, IWordSink, allows ref struct
{
    /// <summary>書込み先。書き終えたら、ここから取り戻す。</summary>
    public TSink Sink;

    private ulong _low, _range;
    private uint _cache, _carry;     // 桁上がりを待つ語と、まだ足していない桁上がり
    private int _pending;            // 待っている語の数。2 つ目からは、すべて 0xFFFFFFFF
    private int _depth;
    private readonly int _maxDepth;

    /// <summary>書込み先を預かって始める。</summary>
    public RangeEncoder(TSink sink, ContextLimits limits = default)
    {
        Sink = sink;
        _range = ulong.MaxValue;
        _maxDepth = limits.MaxDepth;
    }

    /// <inheritdoc/>
    public static bool IsDecoding => false;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Bit(int bit, ref BitModel m)
    {
        CoderChecks.Bit(bit);
        ulong bound = (_range >> 16) * m.P0;
        if (bit == 0) Narrow(0, bound); else Narrow(bound, _range - bound);
        Tables.Learn(ref m, bit);
        return bit;
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Symbol(int symbol, ref Cdf16 m)
    {
        CoderChecks.Symbol(symbol);
        var raw = Tables.Load(ref m);
        var c = Tables.Cumulative(raw);
        Unsafe.SkipInit(out Cdf16 bounds);
        ref ushort f = ref Cdf16.First(ref bounds);
        Tables.Bounds(c).StoreUnsafe(ref f);
        ulong r = _range >> 15;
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
        CoderChecks.Raw(value, bits);
        if (bits > 16) { RawPart(value >> 16, bits - 16); RawPart(value & 0xFFFF, 16); }
        else if (bits > 0) RawPart(value, bits);
        return value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void RawPart(uint value, int bits) { ulong r = _range >> bits; Narrow(r * value, r); }

    /// <inheritdoc/>
    public uint Uniform(uint value, uint n)
    {
        CoderChecks.Uniform(value, n);
        if (n > 1) { ulong r = _range / n; Narrow(r * value, r); }
        return value;
    }

    /// <inheritdoc/>
    public int Counted(int value, CountTable table)
    {
        CoderChecks.Counted(value, table);
        ulong r = _range / (ulong)table.Total;
        Narrow(r * (ulong)table.Before(value), r * (ulong)table.CountOf(value));
        return value;
    }

    /// <summary>書くときは何もしない。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly void Reserve(long count, int bytesPerItem) { }

    /// <summary>書くときは何もしない。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly void ReserveBytes(long bytes) { }

    /// <inheritdoc/>
    public void Enter()
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        if (++_depth > _maxDepth) Throw.TooDeep(false);
    }

    /// <inheritdoc/>
    public void Exit() => _depth--;

    /// <summary>
    /// 最短のバイト数で閉じる。終わりの位置は読む側も計算できるので、直後に別のデータが続いてもよい。
    /// </summary>
    public void Finish()
    {
        int k = Tables.TailBytes(_range);
        ulong below = ulong.MaxValue >> (8 * k);
        ulong v = _low + below;                       // 2^(64−8k) の倍数へ切り上げる
        if (v < _low) _carry = 1;
        v &= ~below;
        FlushPending();
        Sink.WriteTail(v, k);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Narrow(ulong offset, ulong width)
    {
        ulong low = _low + offset;
        if (low < offset) _carry = 1;                 // 和がちょうど 2^64 なら low は 0 になり、ここで見つかる
        _low = low;
        _range = width;
        if (width < 1UL << 32) Shift();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Shift()
    {
        if (_range == 0) throw new InvalidOperationException("幅が 0 になりました。表は BitModel.Uniform か Cdf16.Uniform で作ってください。");
        uint top = (uint)(_low >> 32);
        if (_pending == 0 || top != uint.MaxValue || _carry != 0)
        {
            FlushPending();
            _cache = top;
            _pending = 1;
        }
        else _pending++;
        _low <<= 32;
        _range <<= 32;
        _carry = 0;
    }

    private void FlushPending()
    {
        if (_pending == 0) return;
        Sink.WriteWord(_cache + _carry);
        while (--_pending > 0) Sink.WriteWord(uint.MaxValue + _carry);
    }
}
