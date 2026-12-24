using System.Numerics;

namespace ContextEncDec;

/// <summary>番号の書き方。</summary>
public enum NumberStyle
{
    /// <summary>同じ番号が続く、または 1 ずつ増えることが多い。既定。</summary>
    Runs,
    /// <summary>よく出る番号がある。</summary>
    Frequent,
    /// <summary>偏りがない。学習しない。</summary>
    Even,
    /// <summary>必ず小さい順に並ぶ。小さくなる値は、書くときに例外にする。</summary>
    Ascending,
}

/// <summary>0〜件数−1 の番号の書き方(仕様書 5.4 節)。<c>Number</c> で宣言する。</summary>
public sealed class NumberModel : IResettable
{
    internal const int Moves = 3;                // 直前の動きの種類
    private const int None = -1, OtherMove = 2;

    private readonly NumberStyle _style;
    private readonly int _contexts, _learnedBits;
    private readonly SymbolModel _move;          // Runs: 前と同じ、前 + 1、それ以外
    private readonly FlagModel _digits;          // Runs と Frequent: 上のけたの偏り
    private readonly IntModel _step;             // Ascending: 前との差
    private int _previous = None, _lastMove = OtherMove;

    internal NumberModel(NumberStyle style, int contexts, int learnedBits, SymbolModel move, FlagModel digits, IntModel step)
    {
        _style = style; _contexts = contexts; _learnedBits = learnedBits; _move = move; _digits = digits; _step = step;
    }

    void IResettable.Reset() { _previous = None; _lastMove = OtherMove; }

    /// <summary>番号を書く。件数が 1 なら何も書かない。</summary>
    /// <param name="c">符号化器か復号器。</param>
    /// <param name="value">番号。</param>
    /// <param name="count">件数(1〜2^31−1)。読む側も、同じ値を先に知っていること。</param>
    /// <param name="context">文脈の番号。</param>
    public int Code<TC>(ref TC c, int value, int count, int context = 0) where TC : struct, IContextCoder, allows ref struct
    {
        if ((uint)context >= (uint)_contexts) Throw.Context(TC.IsDecoding, context, _contexts);
        if (count < 1 || !TC.IsDecoding && (uint)value >= (uint)count) Throw.Number(TC.IsDecoding, value, count);
        if (count == 1) return _previous = 0;
        return _previous = _style switch
        {
            NumberStyle.Even => (int)c.Uniform(TC.IsDecoding ? 0 : (uint)value, (uint)count),
            NumberStyle.Frequent => CodeFrequent(ref c, value, count, context),
            NumberStyle.Ascending => CodeAscending(ref c, value, count, context),
            _ => CodeRuns(ref c, value, count, context),
        };
    }

    private int CodeRuns<TC>(ref TC c, int value, int count, int context) where TC : struct, IContextCoder, allows ref struct
    {
        int move = _move.Code(ref c, value == _previous ? 0 : value == _previous + 1 ? 1 : OtherMove, context * Moves + _lastMove);
        if (move == OtherMove)
        {
            value = CodeFrequent(ref c, value, count, context);
            if (TC.IsDecoding && (value == _previous || value == _previous + 1)) Throw.Corrupt("前の番号と同じか次の番号が、違う形で書かれています。");
        }
        else
        {
            value = _previous + move;
            if ((uint)value >= (uint)count) Throw.Number(TC.IsDecoding, value, count);
        }
        _lastMove = move;
        return value;
    }

    private int CodeAscending<TC>(ref TC c, int value, int count, int context) where TC : struct, IContextCoder, allows ref struct
    {
        int from = Math.Max(_previous, 0);
        if (!TC.IsDecoding && value < from) Throw.BadCall(false, $"番号が小さい順に並んでいません({from} の後に {value})。");
        ulong step = _step.Code(ref c, TC.IsDecoding ? 0 : (ulong)(value - from), context * Moves + _lastMove);
        // 件数が前より減っていると、count − from は 0 以下になる。
        if (from >= count || step >= (ulong)(count - from)) Throw.Number(TC.IsDecoding, value, count);
        _lastMove = (int)Math.Min(step, 2);
        return from + (int)step;
    }

    /// <summary>上のけたから 1 ビットずつ、偏りを学びながら書く。学ばない下のけたは、まとめて同じ出やすさで書く。</summary>
    private int CodeFrequent<TC>(ref TC c, int value, int count, int context) where TC : struct, IContextCoder, allows ref struct
    {
        int bits = 32 - BitOperations.LeadingZeroCount((uint)(count - 1)), low = Math.Max(0, bits - _learnedBits), prefix = 0;
        for (int at = bits - 1; at >= low; at--)
        {
            bool one = false;                                        // 1 だと件数以上になるけたは、0 と決まっているので書かない
            if ((long)(prefix * 2 + 1) << at < count)
                one = _digits.Code(ref c, (value >> at & 1) != 0, (context << _learnedBits) + (1 << bits - 1 - at) + prefix);
            prefix = prefix * 2 + (one ? 1 : 0);
        }
        if (low == 0) return prefix;
        int from = prefix << low;
        return from + (int)c.Uniform(TC.IsDecoding ? 0 : (uint)(value - from), (uint)Math.Min(1L << low, count - from));
    }
}
