using System.Numerics;
using System.Runtime.CompilerServices;

namespace ContextEncDec;

/// <summary>種類が決まっている値の書き方。<c>Symbols</c> で宣言する。</summary>
public readonly struct SymbolModel
{
    private readonly ContextModel _owner;
    private readonly int _symbols, _contexts, _high, _low;     // _low が負なら、16 種類以下で表は 1 段だけ

    internal SymbolModel(ContextModel owner, int symbols, int contexts, int high, int low)
    {
        _owner = owner; _symbols = symbols; _contexts = contexts; _high = high; _low = low;
    }

    /// <summary>0〜種類の数−1 の値を書く。範囲外の値と文脈は例外にする。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Code<TC>(ref TC c, int value, int context = 0) where TC : struct, IContextCoder, allows ref struct
    {
        if ((uint)context >= (uint)_contexts) Throw.Context(TC.IsDecoding, context, _contexts);
        if (!TC.IsDecoding && (uint)value >= (uint)_symbols) Throw.Symbol(false, value, _symbols);
        int s;
        if (_low < 0) s = c.Symbol(TC.IsDecoding ? 0 : value, ref _owner.SymbolTable(_high + context));
        else
        {
            int high = c.Symbol(TC.IsDecoding ? 0 : value >> 4, ref _owner.SymbolTable(_high + context));
            s = high << 4 | c.Symbol(TC.IsDecoding ? 0 : value & 15, ref _owner.SymbolTable(_low + context * 16 + high));
        }
        // 使わない番号にも幅があるので、壊れた入力では出てくる。返す前に止める。
        if (TC.IsDecoding && (uint)s >= (uint)_symbols) Throw.Symbol(true, s, _symbols);
        return s;
    }
}

/// <summary><c>bool</c> と有無の書き方。<c>Flag</c> で宣言する。</summary>
public readonly struct FlagModel
{
    private readonly ContextModel _owner;
    private readonly int _contexts, _first;

    internal FlagModel(ContextModel owner, int contexts, int first) { _owner = owner; _contexts = contexts; _first = first; }

    /// <summary>真か偽を書く。範囲外の文脈は例外にする。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Code<TC>(ref TC c, bool value, int context = 0) where TC : struct, IContextCoder, allows ref struct
    {
        if ((uint)context >= (uint)_contexts) Throw.Context(TC.IsDecoding, context, _contexts);
        return c.Bit(value ? 1 : 0, ref _owner.BitTable(_first + context)) != 0;
    }
}

/// <summary>整数の書き方。けた数を文脈つきで、先頭の 1 に続く 4 ビットをけた数ごとの表で、残りをそのまま書く。<c>Integer</c> で宣言する。</summary>
public readonly struct IntModel
{
    internal const int MaxSteps = 5;

    private readonly ContextModel _owner;
    private readonly int _contexts, _length, _lead;

    internal IntModel(ContextModel owner, int contexts, int length, int lead) { _owner = owner; _contexts = contexts; _length = length; _lead = lead; }

    /// <summary>0 以上の整数を書く。負になり得る値は <see cref="CodeSigned"/> で書く。</summary>
    public ulong Code<TC>(ref TC c, ulong value, int context = 0) where TC : struct, IContextCoder, allows ref struct
    {
        if ((uint)context >= (uint)_contexts) Throw.Context(TC.IsDecoding, context, _contexts);
        int digits = 64 - BitOperations.LeadingZeroCount(value), length = 0;
        for (int step = 0; step < MaxSteps; step++)
        {
            int part = c.Symbol(TC.IsDecoding ? 0 : Math.Min(digits - length, 15), ref _owner.SymbolTable(_length + context * MaxSteps + step));
            length += part;
            if (part < 15) break;
        }
        if (length <= 1) return (ulong)length;
        if (length > 64) Throw.Corrupt("整数のけた数が範囲外です。");

        int rest = length - 1, head = Math.Min(rest, 4);
        rest -= head;
        int lead = c.Symbol((int)(value >> rest) & (1 << head) - 1, ref _owner.SymbolTable(_lead + length));
        if (TC.IsDecoding && lead >> head != 0) Throw.Corrupt("整数の上位のけたが範囲外です。");
        ulong result = 1UL << head | (uint)lead;
        while (rest > 0)
        {
            int bits = Math.Min(rest, 16);
            rest -= bits;
            result = result << bits | c.Raw((uint)(value >> rest) & (1u << bits) - 1, bits);
        }
        return result;
    }

    /// <summary>負にもなる整数や、差を書く。0 に近いほど短くなる。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public long CodeSigned<TC>(ref TC c, long value, int context = 0) where TC : struct, IContextCoder, allows ref struct
    {
        ulong z = Code(ref c, (ulong)(value << 1 ^ value >> 63), context);
        return (long)(z >> 1) ^ -(long)(z & 1);
    }
}
