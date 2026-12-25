using System.Runtime.CompilerServices;

namespace ContextEncDec;

/// <summary>キーと番号の対応。大きい番号表は、利用側がこれを実装して渡せる。書いている間は中身を変えないこと。</summary>
/// <typeparam name="TKey">キーの型。</typeparam>
public interface IKeyNumbers<TKey>
{
    /// <summary>キーの件数。</summary>
    int Count { get; }

    /// <summary>番号(0〜件数−1)のキー。</summary>
    TKey this[int number] { get; }

    /// <summary>キーの番号。なければ −1。</summary>
    int IndexOf(TKey key);
}

/// <summary>キーの型から、親の番号表を引く。</summary>
public interface IContextKeys
{
    /// <summary>そのキーの番号表。なければ例外にする。</summary>
    IKeyNumbers<TKey> Of<TKey>() where TKey : notnull;
}

/// <summary>番号表の中の、続いた一部分。</summary>
/// <param name="First">先頭の番号。</param>
/// <param name="Count">件数。</param>
public readonly record struct KeyRange(int First, int Count);

/// <summary>番号を使っている間に、番号表が変わったことに気づくための入口。</summary>
internal interface IKeyTable
{
    /// <summary>空に戻した回数。</summary>
    long Generation { get; }

    /// <summary>番号を使い始めた。以後は足せない。</summary>
    void StartUse();
}

/// <summary>
/// 書いたキーの番号表(仕様書 5.4 節)。親を書くモデルが <c>Keys</c> で宣言し、1 件書くたびに <see cref="Add"/> で足す。
/// 表そのものは書かない。読む側も、親を読みながら同じ表を作る。宣言したモデルを初期化したときだけ、空に戻る。
/// </summary>
/// <typeparam name="TKey">キーの型。等しいとみなすキーは、中身も同じでなければならない。</typeparam>
public sealed class KeyNumbers<TKey> : IKeyNumbers<TKey>, IResettable, IKeyTable where TKey : notnull
{
    private readonly int _capacity;
    private readonly IEqualityComparer<TKey>? _comparer;
    private readonly List<TKey> _keys = [];
    private Dictionary<TKey, int>? _numbers;             // 書くときだけ使う。読むときは作らず、メモリを節約する
    private bool _fromReading, _inUse;
    private long _generation;

    internal KeyNumbers(int capacity, IEqualityComparer<TKey>? comparer) { _capacity = capacity; _comparer = comparer ?? MixedKeys<TKey>.ForType; }

    /// <inheritdoc/>
    public int Count => _keys.Count;

    /// <inheritdoc/>
    public TKey this[int number] => _keys[number];

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">読込みで作った表である。</exception>
    public int IndexOf(TKey key)
    {
        if (_keys.Count == 0) return -1;
        if (_fromReading) throw new InvalidOperationException("読込みで作った番号表は、書込みに使えません。");
        return _numbers!.TryGetValue(key, out int number) ? number : -1;
    }

    /// <summary>親を 1 件書くたびに、値モデルの <c>Code</c> が返したキーを足す。番号は、足した順に 0 から付く。</summary>
    /// <param name="c">符号化器か復号器。</param>
    /// <param name="key">キー。同じキーを 2 回足すと、書くときに例外になる。</param>
    public void Add<TC>(ref TC c, TKey key) where TC : struct, IContextCoder, allows ref struct
    {
        // 値型のキーは null にならない。最適化の前のコードが、null と比べるだけのためにボックス化しないように、先に型で分ける。
        if (!typeof(TKey).IsValueType && key is null) Throw.BadKey(TC.IsDecoding);
        if (_inUse) Throw.BadUse(TC.IsDecoding, "番号を使い始めた番号表に、キーは足せません。親をすべて書いてから、子を書いてください。");
        if (_keys.Count >= _capacity) Throw.BadUse(TC.IsDecoding, $"番号表の件数が、上限の {_capacity} を超えます。");
        if (_keys.Count == 0) _fromReading = TC.IsDecoding;
        else if (_fromReading != TC.IsDecoding) throw new InvalidOperationException("1 つの番号表に、書込みと読込みの両方では足せません。");

        if (!TC.IsDecoding && !(_numbers ??= new(_comparer)).TryAdd(key, _keys.Count)) throw new ArgumentException($"同じキーが 2 回あります: {key}", nameof(key));
        _keys.Add(key);
    }

    long IKeyTable.Generation => _generation;

    void IKeyTable.StartUse() => _inUse = true;

    long IResettable.WorkBytes => (long)_keys.Capacity * Unsafe.SizeOf<TKey>()
        + (long)(_numbers?.Capacity ?? 0) * (Unsafe.SizeOf<TKey>() + 20);

    void IResettable.Reset()
    {
        _keys.Clear();
        _numbers?.Clear();
        _inUse = false;
        _generation++;
    }
}

/// <summary>番号表と参照のための、拡張メソッド。</summary>
public static class KeyNumbersExtensions
{
    /// <summary>
    /// わかっている先頭の列に合うキーの範囲を、二分探索で求める。番号表は、その列の順に並んでいること。
    /// </summary>
    /// <param name="keys">番号表。</param>
    /// <param name="compare">わかっている列だけを比べる関数。番号表のキーのほうが小さければ負、合えば 0、大きければ正を返す。</param>
    /// <returns>合うキーの範囲。1 つもなければ、件数は 0。</returns>
    public static KeyRange FindRange<TKey>(this IKeyNumbers<TKey> keys, Func<TKey, int> compare)
    {
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(compare);
        int first = FirstAtLeast(keys, compare, 0, 0);
        return new KeyRange(first, FirstAtLeast(keys, compare, first, 1) - first);
    }

    /// <summary>比べた結果が <paramref name="sign"/> 以上になる、最初の番号。</summary>
    private static int FirstAtLeast<TKey>(IKeyNumbers<TKey> keys, Func<TKey, int> compare, int low, int sign)
    {
        int high = keys.Count;
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            if (Math.Sign(compare(keys[middle])) < sign) low = middle + 1; else high = middle;
        }
        return low;
    }

    /// <summary>null があり得る、値型のキーを番号で書く。</summary>
    /// <param name="reference">参照のモデル。</param>
    /// <param name="c">符号化器か復号器。</param>
    /// <param name="key">親のキー。親がなければ null。</param>
    /// <param name="context">文脈の番号。</param>
    public static TKey? CodeOrNull<TKey, TC>(this ReferenceModel<TKey> reference, ref TC c, TKey? key, int context = 0)
        where TKey : struct where TC : struct, IContextCoder, allows ref struct
    {
        ArgumentNullException.ThrowIfNull(reference);
        return reference.CodePresence(ref c, key.HasValue, context) ? reference.Code(ref c, key.GetValueOrDefault(), context) : null;
    }
}
