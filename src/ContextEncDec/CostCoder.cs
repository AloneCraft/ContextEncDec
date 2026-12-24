using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace ContextEncDec;

/// <summary>書かずに、書いたときの大きさ(ビット)だけを測る。小数を使うのは、この測定だけである。</summary>
internal struct CostCoder(ContextLimits limits) : IContextCoder
{
    private readonly int _maxDepth = limits.MaxDepth;
    private int _depth;

    public double Bits;

    public static bool IsDecoding => false;

    public int Bit(int bit, ref BitModel m)
    {
        CoderChecks.Bit(bit);
        Bits -= Math.Log2((bit == 0 ? m.P0 : 65536 - m.P0) / 65536.0);
        Tables.Learn(ref m, bit);
        return bit;
    }

    public int Symbol(int symbol, ref Cdf16 m)
    {
        CoderChecks.Symbol(symbol);
        var raw = Tables.Load(ref m);
        var c = Tables.Cumulative(raw);
        var f = Tables.Bounds(c);
        int lo = symbol == 0 ? 0 : f.GetElement(symbol - 1), hi = symbol == 15 ? 32768 : f.GetElement(symbol);
        Bits -= Math.Log2((hi - lo) / 32768.0);
        Tables.Learn(ref m, raw, c, symbol);
        return symbol;
    }

    public uint Raw(uint value, int bits)
    {
        CoderChecks.Raw(value, bits);
        Bits += bits;
        return value;
    }

    public uint Uniform(uint value, uint n)
    {
        CoderChecks.Uniform(value, n);
        Bits += Math.Log2(n);
        return value;
    }

    public int Counted(int value, CountTable table)
    {
        CoderChecks.Counted(value, table);
        Bits -= Math.Log2((double)table.CountOf(value) / table.Total);
        return value;
    }

    public readonly void Reserve(long count, int bytesPerItem) { }
    public readonly void ReserveBytes(long bytes) { }

    public void Enter()
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        if (++_depth > _maxDepth) Throw.TooDeep(false);
    }

    public void Exit() => _depth--;
}
