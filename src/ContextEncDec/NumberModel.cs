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
    /// <summary>前に出た並びが、また出る。件数は 65,536 以下で、1 通の中では変えられない。文脈は 1 つだけ。</summary>
    Follow,
}

/// <summary>0〜件数−1 の番号の書き方(仕様書 5.4 節)。<c>Number</c> で宣言する。</summary>
public sealed class NumberModel : IResettable
{
    internal const int Moves = 3;                // 直前の動きの種類
    private const int None = -1, OtherMove = 2;

    internal const int FollowHits = 3 * MaxRun;  // 予想の段 3 つ × 続いた回数
    private const int MaxRun = 16, MaxFollowCount = 65536;

    private readonly NumberStyle _style;
    private readonly int _contexts, _learnedBits;
    private readonly SymbolModel _move;          // Runs: 前と同じ、前 + 1、それ以外
    private readonly FlagModel _digits;          // Runs、Frequent、Follow: 上のけたの偏り
    private readonly IntModel _step;             // Ascending: 前との差
    private readonly FlagModel _hit;             // Follow: 予想が当たったか
    private int _previous = None, _lastMove = OtherMove;

    // Follow の予想。値の上位 16 ビットには、入れたときの _stamp を付ける。_stamp が違えば「なし」とみなすので、
    // 初期化のたびに表を消さなくてよい。
    private readonly uint[] _afterTwo = [];      // 直前の 2 つの番号から
    private uint[] _afterOne = [];               // 直前の番号から
    private uint _stamp = 1;
    private int _beforePrevious, _followCount, _run;

    internal NumberModel(NumberStyle style, int contexts, int learnedBits, SymbolModel move, FlagModel hit, FlagModel digits, IntModel step)
    {
        _style = style; _contexts = contexts; _learnedBits = learnedBits; _move = move; _hit = hit; _digits = digits; _step = step;
        if (style == NumberStyle.Follow) _afterTwo = new uint[65536];
    }

    long IResettable.WorkBytes => _afterOne.Length * 4L;

    void IResettable.Reset()
    {
        _previous = None;
        _lastMove = OtherMove;
        _followCount = _run = 0;
        if (_style != NumberStyle.Follow || ++_stamp <= ushort.MaxValue) return;
        Array.Clear(_afterTwo);
        Array.Clear(_afterOne);
        _stamp = 1;
    }

    /// <summary>番号を書く。件数が 1 なら何も書かない。</summary>
    /// <param name="c">符号化器か復号器。</param>
    /// <param name="value">番号。</param>
    /// <param name="count">件数(1〜2^31−1)。読む側も、同じ値を先に知っていること。</param>
    /// <param name="context">文脈の番号。</param>
    public int Code<TC>(ref TC c, int value, int count, int context = 0) where TC : struct, IContextCoder, allows ref struct
    {
        if ((uint)context >= (uint)_contexts) Throw.Context(TC.IsDecoding, context, _contexts);
        if (count < 1 || !TC.IsDecoding && (uint)value >= (uint)count) Throw.Number(TC.IsDecoding, value, count);
        if (_style == NumberStyle.Follow) return CodeFollow(ref c, value, count);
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

    private int CodeFollow<TC>(ref TC c, int value, int count) where TC : struct, IContextCoder, allows ref struct
    {
        if (count != _followCount) StartFollow(TC.IsDecoding, count);
        if (count == 1) return 0;

        ref uint afterTwo = ref _afterTwo[(uint)_previous * 2654435761u + (uint)_beforePrevious * 2654445111u >> 16];
        ref uint afterOne = ref _afterOne[_previous];
        int guess, level;
        if (afterTwo >> 16 == _stamp) { guess = (ushort)afterTwo; level = 2; }
        else if (afterOne >> 16 == _stamp) { guess = (ushort)afterOne; level = 1; }
        else { guess = _previous + 1 < count ? _previous + 1 : 0; level = 0; }

        if (_hit.Code(ref c, value == guess, level * MaxRun + Math.Min(_run, MaxRun - 1))) { value = guess; _run++; }
        else
        {
            _run = 0;
            value = CodeFrequent(ref c, value, count, 0);
            if (TC.IsDecoding && value == guess) Throw.Corrupt("予想と同じ番号が、外れとして書かれています。");
        }
        afterTwo = afterOne = _stamp << 16 | (uint)value;
        _beforePrevious = _previous;
        return _previous = value;
    }

    private void StartFollow(bool decoding, int count)
    {
        if (_followCount != 0) Throw.BadCall(decoding, $"Follow では、件数を途中で変えられません({_followCount} から {count})。");
        if (count > MaxFollowCount) Throw.BadCall(decoding, $"Follow で書けるのは、件数が {MaxFollowCount} までの番号です(件数 {count})。");
        if (_afterOne.Length <= count) _afterOne = new uint[count + 1];
        _followCount = _previous = _beforePrevious = count;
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
