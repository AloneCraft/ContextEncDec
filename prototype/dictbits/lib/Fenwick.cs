namespace ContextEncDec;
/// 番号ごとの回数。足す、減らす、累計、探すが、どれも log2(種類) の手間
public sealed class Fenwick
{
    readonly long[] _t; readonly int[] _c; readonly int _top; public long Total { get; private set; }
    public Fenwick(ReadOnlySpan<int> counts) { _c = counts.ToArray(); _t = new long[_c.Length + 1]; for (int i = 0; i < _c.Length; i++) { _t[i + 1] += _c[i]; int j = i + 1 + (i + 1 & -(i + 1)); if (j < _t.Length) _t[j] += _t[i + 1]; Total += _c[i]; } _top = _c.Length == 0 ? 0 : 1 << System.Numerics.BitOperations.Log2((uint)_c.Length); }
    public int Get(int i) => _c[i];
    public void Add(int i, int d) { _c[i] += d; Total += d; for (i++; i < _t.Length; i += i & -i) _t[i] += d; }
    public long Before(int i) { long s = 0; for (; i > 0; i -= i & -i) s += _t[i]; return s; }
    public int Find(long q) { int p = 0; for (int b = _top; b > 0; b >>= 1) if (p + b < _t.Length && _t[p + b] <= q) { p += b; q -= _t[p]; } return p; }
}
