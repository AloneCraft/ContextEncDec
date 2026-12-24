using System.Numerics;

namespace ContextEncDec;

/// <summary>番号ごとの回数の表。回数の変更、累計、番号探しを、種類の数の対数の手間で行う。</summary>
public sealed class CountTable
{
    private int[] _counts = [];
    private int[] _tree = [0];       // 二分木の累計。1 番から使う
    private int _kinds, _top;

    internal CountTable() { }

    /// <summary>回数の合計。</summary>
    public long Total { get; private set; }

    /// <summary>広がった領域の大きさ。</summary>
    internal long WorkBytes => _counts.Length * 4L + _tree.Length * 4L;

    /// <summary>回数を入れ直す。合計が 2^31−1 を超えたら例外にする。</summary>
    internal void Set(ReadOnlySpan<int> counts)
    {
        long total = 0;
        foreach (int n in counts)
        {
            if (n < 0) throw new ArgumentOutOfRangeException(nameof(counts), "回数が負です。");
            total += n;
        }
        if (total > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(counts), "回数の合計が 2^31−1 を超えます。");

        if (_counts.Length < counts.Length)
        {
            _counts = new int[counts.Length];
            _tree = new int[counts.Length + 1];
        }
        _kinds = counts.Length;
        _top = _kinds == 0 ? 0 : (int)BitOperations.RoundUpToPowerOf2((uint)_kinds + 1) >> 1;
        counts.CopyTo(_counts);
        _tree.AsSpan(0, _kinds + 1).Clear();
        for (int i = 1; i <= _kinds; i++)
        {
            _tree[i] += counts[i - 1];
            int parent = i + (i & -i);
            if (parent <= _kinds) _tree[parent] += _tree[i];
        }
        Total = total;
    }

    /// <summary>番号の回数を 1 減らす。</summary>
    internal void Decrease(int value)
    {
        if ((uint)value >= (uint)_kinds || _counts[value] == 0) throw new ArgumentOutOfRangeException(nameof(value), "残りが 0 の番号です。");
        _counts[value]--;
        Total--;
        for (int i = value + 1; i <= _kinds; i += i & -i) _tree[i]--;
    }

    internal int CountOf(int value) => (uint)value < (uint)_kinds ? _counts[value] : 0;

    /// <summary>その番号より前の、回数の累計。</summary>
    internal long Before(int value)
    {
        long sum = 0;
        for (int i = value; i > 0; i &= i - 1) sum += _tree[i];
        return sum;
    }

    /// <summary>累計で <paramref name="at"/> 番目(0 から)の番号を探す。at は合計より小さいこと。</summary>
    internal int Find(long at)
    {
        int found = 0;
        for (int step = _top; step > 0; step >>= 1)
        {
            int next = found + step;
            if (next <= _kinds && _tree[next] <= at) { found = next; at -= _tree[next]; }
        }
        return found;
    }
}
