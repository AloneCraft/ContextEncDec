namespace ContextEncDec;

/// <summary>
/// 残り回数による番号の書き方(仕様書 5.5 節)。先に番号ごとの正確な回数を書き、番号が 1 回出るたびに、その回数を 1 減らす。
/// <c>Counts</c> で宣言する。1 通ごとに空へ戻る。
/// </summary>
public sealed class CountModel : IResettable
{
    private const int FirstCapacity = 1024;

    private readonly FlagModel _allOne;
    private readonly IntModel _count;
    private readonly CountTable _left = new();
    private int[] _read = [];

    internal CountModel(FlagModel allOne, IntModel count) { _allOne = allOne; _count = count; }

    /// <summary>回数の表を書く。番号を書く前に 1 回呼ぶ。もう一度呼ぶと、表を入れ替える。</summary>
    /// <param name="c">符号化器か復号器。</param>
    /// <param name="counts">番号ごとの回数。どれも 1 以上で、合計は 2^31−1 まで。復号では使わない。</param>
    /// <param name="kinds">番号の種類の数(1 以上)。読む側も、同じ値を先に知っていること。</param>
    public void Begin<TC>(ref TC c, scoped ReadOnlySpan<int> counts, int kinds) where TC : struct, IContextCoder, allows ref struct
    {
        if (kinds < 1) Throw.BadCall(TC.IsDecoding, $"種類の数 {kinds} は使えません。1 以上にしてください。");
        if (TC.IsDecoding) { ReadCounts(ref c, kinds); return; }

        if (counts.Length != kinds) throw new ArgumentException($"回数が {counts.Length} 個あります。種類の数 {kinds} と同じにしてください。", nameof(counts));
        if (counts.ContainsAnyInRange(int.MinValue, 0)) throw new ArgumentOutOfRangeException(nameof(counts), "回数は、どれも 1 以上にしてください。");
        _left.Set(counts);                               // 合計が大きすぎれば、書く前に例外になる
        if (_allOne.Code(ref c, _left.Total == kinds)) return;
        foreach (int n in counts) _count.Code(ref c, (ulong)(n - 1));
    }

    private void ReadCounts<TC>(ref TC c, int kinds) where TC : struct, IContextCoder, allows ref struct
    {
        c.Reserve(kinds, 2 * sizeof(int));               // 種類の数だけの表を 2 つ持つ
        bool allOne = _allOne.Code(ref c, false);
        long total = 0;
        for (int i = 0; i < kinds; i++)
        {
            if (i == _read.Length) Array.Resize(ref _read, (int)Math.Min(Math.Max(FirstCapacity, i * 2L), kinds));     // 読めた分だけ広げる
            ulong more = allOne ? 0 : _count.Code(ref c, 0);
            if (more >= int.MaxValue || (total += (long)more + 1) > int.MaxValue) Throw.Corrupt("回数の合計が 2^31−1 を超えます。");
            _read[i] = (int)more + 1;
        }
        _left.Set(_read.AsSpan(0, kinds));
    }

    /// <summary>番号を書き、その残りを 1 減らす。残りが 0 の番号は書けない。</summary>
    public int Code<TC>(ref TC c, int value) where TC : struct, IContextCoder, allows ref struct
    {
        value = c.Counted(value, _left);
        _left.Decrease(value);
        return value;
    }

    long IResettable.WorkBytes => _read.Length * 4L + _left.WorkBytes;

    void IResettable.Reset() => _left.Set([]);
}
