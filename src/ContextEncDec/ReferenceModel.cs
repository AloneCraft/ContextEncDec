namespace ContextEncDec;

/// <summary>先に書いた親のキーを、番号表の番号で書く(仕様書 5.4 節)。<c>Reference</c> で宣言する。</summary>
/// <typeparam name="TKey">キーの型。</typeparam>
public sealed class ReferenceModel<TKey> : IResettable where TKey : notnull
{
    private readonly IKeyNumbers<TKey> _keys;
    private readonly IKeyTable? _table;                  // 利用側が作った番号表なら null
    private readonly IntModel _count;
    private readonly FlagModel _present;
    private readonly NumberModel _number;
    private bool _started;
    private int _startCount;
    private long _startGeneration;

    internal ReferenceModel(IKeyNumbers<TKey> keys, IntModel count, FlagModel present, NumberModel number)
    {
        _keys = keys; _table = keys as IKeyTable; _count = count; _present = present; _number = number;
    }

    /// <summary>必ずある親のキーを書く。番号表にないキーは、書くときに例外にする。</summary>
    public TKey Code<TC>(ref TC c, TKey key, int context = 0) where TC : struct, IContextCoder, allows ref struct
    {
        Start(ref c);
        return CodeWithin(ref c, key, new KeyRange(0, _startCount), context);
    }

    /// <summary>候補の中から、必ずある親のキーを書く。候補の中にないキーは、書くときに例外にする。</summary>
    /// <param name="c">符号化器か復号器。</param>
    /// <param name="key">親のキー。</param>
    /// <param name="candidates">候補の範囲。<see cref="KeyNumbersExtensions.FindRange"/> で求める。読む側も、同じ範囲を先に知っていること。</param>
    /// <param name="context">文脈の番号。</param>
    public TKey Code<TC>(ref TC c, TKey key, KeyRange candidates, int context = 0) where TC : struct, IContextCoder, allows ref struct
    {
        Start(ref c);
        if (candidates.First < 0 || candidates.Count < 0 || candidates.First > _startCount - candidates.Count)
            Throw.BadCall(TC.IsDecoding, $"候補の範囲(先頭 {candidates.First}、件数 {candidates.Count})が、番号表の件数 {_startCount} からはみ出しています。");
        return CodeWithin(ref c, key, candidates, context);
    }

    /// <summary>
    /// null があり得る親のキーを書く。値型のキーでは、同じ名前の拡張メソッド
    /// (<see cref="KeyNumbersExtensions.CodeOrNull"/>)が選ばれるように、<c>TKey?</c> の値を渡す。
    /// </summary>
    public TKey? CodeOrNull<TC>(ref TC c, TKey? key, int context = 0) where TC : struct, IContextCoder, allows ref struct
    {
        // 値型のキーは null にならない。最適化の前のコードが、null と比べるだけのためにボックス化しないように、先に型で分ける。
        if (CodePresence(ref c, typeof(TKey).IsValueType || key is not null, context)) return Code(ref c, key!, context);
        if (default(TKey) is not null) Throw.Corrupt("null にならないキーが null です。");       // 値型なので null を返せない
        return default;
    }

    /// <summary>null でないかを書く。</summary>
    internal bool CodePresence<TC>(ref TC c, bool present, int context) where TC : struct, IContextCoder, allows ref struct
    {
        Start(ref c);
        return _present.Code(ref c, present, context);
    }

    private TKey CodeWithin<TC>(ref TC c, TKey key, KeyRange range, int context) where TC : struct, IContextCoder, allows ref struct
    {
        int number = 0;
        if (!TC.IsDecoding)
        {
            if (!typeof(TKey).IsValueType) ArgumentNullException.ThrowIfNull(key);       // 理由は CodeOrNull と同じ
            number = _keys.IndexOf(key) - range.First;
            if ((uint)number >= (uint)range.Count)
                throw new ArgumentException(range.Count == _startCount ? $"親にないキーです: {key}" : $"候補の中にないキーです: {key}", nameof(key));
        }
        number = _number.Code(ref c, number, range.Count, context);
        return TC.IsDecoding ? _keys[range.First + number] : key;
    }

    /// <summary>初期化の後の最初の 1 回だけ、番号表の件数を書く。2 回目からは、番号表が変わっていないことを確かめる。</summary>
    private void Start<TC>(ref TC c) where TC : struct, IContextCoder, allows ref struct
    {
        int count = _keys.Count;
        long generation = _table?.Generation ?? 0;
        if (_started)
        {
            if (count != _startCount || generation != _startGeneration)
                throw new InvalidOperationException("子を書いている途中で、親の番号表が変わりました。番号表を宣言したモデルを、途中で初期化しないでください。");
            return;
        }
        _table?.StartUse();
        if (_count.Code(ref c, (ulong)count) != (ulong)count) Throw.Corrupt("親の件数が、書いたときと違います。");
        _started = true;
        _startCount = count;
        _startGeneration = generation;
    }

    long IResettable.WorkBytes => 0;

    void IResettable.Reset() => _started = false;
}
