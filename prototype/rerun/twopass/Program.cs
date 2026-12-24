using System.IO.Compression; using ContextEncDec; using MemoryPack;
static int Brotli(byte[] d) { var o = new byte[BrotliEncoder.GetMaxCompressedLength(d.Length)]; if (!BrotliEncoder.TryCompress(d, o, out int n, 9, 24)) throw new Exception(); return n; }
static long Size(Table m) { var b = ContextCoder.Encode(0, m); ContextCoder.Decode(b, m); return b.Length; }
static void Show(string n, long b, int rows) => Console.WriteLine($"  {n,-40} {b,10:N0} バイト {b * 8.0 / rows,7:F3} ビット/行");
var g = new Random(5);
Console.WriteLine("A. 並べた複合キー(前の行と同じ列の数 + 最初に違う列の差 + 残りの列)");
{
    var lines = new List<int[]>(); for (int o = 0; o < 100000; o++) for (int k = g.Next(1, 6), l = 1; l <= k; l++) lines.Add([o, l]);
    var sparse = new List<int[]>(); for (int o = 0; o < 100000; o++) if (g.Next(10) < 7) for (int k = g.Next(1, 6), l = 1; l <= k; l++) if (g.Next(20) > 0) sparse.Add([o, l]);
    var stock = new List<int[]>(); for (int w = 0; w < 20; w++) for (int p = 0; p < 5000; p++) if (g.Next(5) == 0) { int d = g.Next(30); for (int k = g.Next(1, 25); k > 0; k--) { stock.Add([w, p, d]); d += g.Next(1, 8); } }
    foreach (var (n, t) in new[] { ("明細(注文,行番号)", lines), ("明細 欠番あり", sparse), ("在庫(倉庫,商品,日)", stock) })
    { Show(n + " 列ごとに整数", Size(new Plain(t)), t.Count); Show(n + " 列ごとに前との差", Size(new Deltas(t)), t.Count); Show(n + " 複合キーの一般形", Size(new SortedKey(t)), t.Count); }
}
Console.WriteLine("B. 複合外部キーの候補の絞り込み(ロット(倉庫,商品,番号)を指す)");
{
    var keys = new List<int[]>(); for (int w = 0; w < 20; w++) for (int p = 0; p < 2000; p++) if (g.Next(2) == 0) for (int k = g.Next(1, 7), l = 1; l <= k; l++) keys.Add([w, p, l]);
    var refs = Enumerable.Range(0, 100000).Select(_ => g.Next(keys.Count)).ToArray(); Console.WriteLine($"  親 {keys.Count:N0} 件");
    foreach (int known in new[] { 0, 1, 2 }) Show($"先にわかっている列 {known} 個", Size(new Narrowed(keys, refs, known)), refs.Length);
}
Console.WriteLine("C. 行ごと、列ごと、値の一覧");
{
    int n = 200000; int[] fees = [0, 500, 800, 1200, 1980]; var prices = Enumerable.Range(0, 1000).Select(_ => g.Next(1, 100000)).ToArray(); var words = Enumerable.Range(0, 200).Select(i => "備考の定型文" + g.Next(1000000) + "です").ToArray();
    var day = new int[n]; var fee = new int[n]; var price = new int[n]; var free = new int[n]; var note = new string[n];
    for (int i = 0; i < n; i++) { day[i] = 20000 + i / 270; fee[i] = fees[(int)(5 * Math.Pow(g.NextDouble(), 2))]; price[i] = prices[(int)(1000 * Math.Pow(g.NextDouble(), 2))]; free[i] = g.Next(1, 100000); note[i] = g.Next(100) < 5 ? "電話 " + g.Next(1000000) : words[(int)(200 * Math.Pow(g.NextDouble(), 3))]; }
    var ints = new[] { fee, price, free }; string[] names = ["送料(5 種類)", "価格(1,000 種類)", "値が毎回違う数"];
    long row = Size(new Rows(day, ints, note, false)), col = Size(new Rows(day, ints, note, true)); Show("行ごと", row, n); Show("列ごと(同じ書き方)", col, n);
    var packRow = MemoryPackSerializer.Serialize(Enumerable.Range(0, n).Select(i => (day[i], fee[i], price[i], free[i], note[i])).ToArray());
    var packCol = new object[] { day, fee, price, free }.Cast<int[]>().Select(x => MemoryPackSerializer.Serialize(x)).Append(MemoryPackSerializer.Serialize(note)).SelectMany(x => x).ToArray();
    Show("行ごと MemoryPack + Brotli 9", Brotli(packRow), n); Show("列ごと MemoryPack + Brotli 9", Brotli(packCol), n);
    for (int i = 0; i < 3; i++) { Show(names[i] + " 整数のまま", Size(new Plain([.. ints[i].Select(x => new[] { x })])), n); Show(names[i] + " 値の一覧+番号", Size(new Distinct(ints[i])), n); }
    Show("備考 Text(既出の番号)", Size(new Words(note, false)), n); Show("備考 値の一覧+番号", Size(new Words(note, true)), n);
}
public abstract class Table : ContextModel<int> { protected static void Same<TC>(bool ok) where TC : struct, IContextCoder, allows ref struct { if (TC.IsDecoding && !ok) throw new Exception("復号の結果が違う"); } }
public sealed class Plain : Table
{
    readonly List<int[]> _r; readonly IntModel _i; public Plain(List<int[]> r) { _r = r; _i = Integer(r[0].Length); }
    public override int Code<TC>(ref TC c, int _) { foreach (var r in _r) for (int k = 0; k < r.Length; k++) Same<TC>((int)_i.Code(ref c, TC.IsDecoding ? 0 : (ulong)r[k], k) == r[k]); return 0; }
}
public sealed class Deltas : Table
{
    readonly List<int[]> _r; readonly IntModel _i; public Deltas(List<int[]> r) { _r = r; _i = Integer(r[0].Length); }
    public override int Code<TC>(ref TC c, int _) { var p = new int[_r[0].Length]; foreach (var r in _r) for (int k = 0; k < r.Length; k++) { int x = p[k] + (int)_i.CodeSigned(ref c, TC.IsDecoding ? 0 : r[k] - p[k], k); Same<TC>(x == r[k]); p[k] = x; } return 0; }
}
/// 小さい順に並び、重ならない複合キー
public sealed class SortedKey : Table
{
    readonly List<int[]> _r; readonly int _n; readonly SymbolModel _same; readonly IntModel _step, _rest;
    public SortedKey(List<int[]> r) { _r = r; _n = r[0].Length; _same = Symbols(_n, _n + 1); _step = Integer(_n * 2); _rest = Integer(_n); }
    public override int Code<TC>(ref TC c, int _)
    {
        var p = new int[_n]; bool first = true; int last = _n, small = 0;
        foreach (var r in _r)
        {
            int k = 0; if (!first) { if (!TC.IsDecoding) while (r[k] == p[k]) k++; k = _same.Code(ref c, k, last); last = k; }
            var x = p.ToArray(); if (first) x[0] = (int)_rest.Code(ref c, TC.IsDecoding ? 0 : (ulong)r[0], 0); else { ulong d = _step.Code(ref c, TC.IsDecoding ? 0 : (ulong)(r[k] - p[k] - 1), k * 2 + small); small = d == 0 ? 1 : 0; x[k] = p[k] + 1 + (int)d; }
            for (int j = k + 1; j < _n; j++) x[j] = (int)_rest.Code(ref c, TC.IsDecoding ? 0 : (ulong)r[j], j);
            Same<TC>(x.AsSpan().SequenceEqual(r)); p = x; first = false;
        }
        return 0;
    }
}
/// 親のキーは並んでいる。先頭の known 列がわかっていれば、それに合う範囲だけを候補にする
public sealed class Narrowed : Table
{
    readonly List<int[]> _k; readonly int[] _r; readonly int _known; readonly NumberModel _m; public Narrowed(List<int[]> k, int[] r, int known) { _k = k; _r = r; _known = known; _m = Number(NumberStyle.Even); }
    int Bound(int[] key, bool upper) { int lo = 0, hi = _k.Count; while (lo < hi) { int mid = (lo + hi) / 2, cmp = 0; for (int j = 0; j < _known && cmp == 0; j++) cmp = _k[mid][j].CompareTo(key[j]); if (cmp < 0 || upper && cmp == 0) lo = mid + 1; else hi = mid; } return lo; }
    public override int Code<TC>(ref TC c, int _) { foreach (int r in _r) { int a = Bound(_k[r], false), n = Bound(_k[r], true) - a; Same<TC>(a + _m.Code(ref c, TC.IsDecoding ? 0 : r - a, n) == r); } return 0; }
}
public sealed class Rows : Table
{
    readonly int[] _d; readonly int[][] _i; readonly string[] _s; readonly bool _col; readonly IntModel _day; readonly IntModel[] _m; readonly TextModel _t;
    public Rows(int[] d, int[][] i, string[] s, bool col) { _d = d; _i = i; _s = s; _col = col; _day = Integer(); _m = [.. i.Select(_ => Integer())]; _t = Text(); }
    public override int Code<TC>(ref TC c, int _)
    {
        int n = _d.Length, p = 0; void Nop() { }
        if (_col) { for (int r = 0; r < n; r++) Day(ref c, r, ref p); for (int k = 0; k < _m.Length; k++) for (int r = 0; r < n; r++) Int(ref c, k, r); for (int r = 0; r < n; r++) Str(ref c, r); }
        else for (int r = 0; r < n; r++) { Day(ref c, r, ref p); for (int k = 0; k < _m.Length; k++) Int(ref c, k, r); Str(ref c, r); }
        return 0;
    }
    void Day<TC>(ref TC c, int r, ref int p) where TC : struct, IContextCoder, allows ref struct { p += (int)_day.CodeSigned(ref c, TC.IsDecoding ? 0 : _d[r] - p); Same<TC>(p == _d[r]); }
    void Int<TC>(ref TC c, int k, int r) where TC : struct, IContextCoder, allows ref struct => Same<TC>((int)_m[k].Code(ref c, TC.IsDecoding ? 0 : (ulong)_i[k][r]) == _i[k][r]);
    void Str<TC>(ref TC c, int r) where TC : struct, IContextCoder, allows ref struct => Same<TC>(_t.Code(ref c, TC.IsDecoding ? "" : _s[r]) == _s[r]);
}
/// 1 回目で違う値を集めて並べ、2 回目で番号を書く
public sealed class Distinct : Table
{
    readonly int[] _v, _u; readonly Dictionary<int, int> _at; readonly IntModel _gap; readonly NumberModel _m;
    public Distinct(int[] v) { _v = v; _u = [.. v.Distinct().Order()]; _at = _u.Select((x, i) => (x, i)).ToDictionary(x => x.x, x => x.i); _gap = Integer(); _m = Number(NumberStyle.Frequent, learnedBits: 16); }
    public override int Code<TC>(ref TC c, int _) { int n = (int)_gap.Code(ref c, TC.IsDecoding ? 0 : (ulong)_u.Length), p = 0; var u = new int[n]; for (int i = 0; i < n; i++) u[i] = p += (int)_gap.Code(ref c, TC.IsDecoding ? 0 : (ulong)(_u[i] - p)); foreach (int x in _v) Same<TC>(u[_m.Code(ref c, TC.IsDecoding ? 0 : _at[x], n)] == x); return 0; }
}
public sealed class Words : Table
{
    readonly string[] _v, _u; readonly bool _list; readonly Dictionary<string, int> _at; readonly IntModel _n, _share; readonly TextModel _t; readonly NumberModel _m; readonly FlagModel _once;
    public Words(string[] v, bool list) { _v = v; _list = list; _u = [.. v.Distinct().Order(StringComparer.Ordinal)]; _at = _u.Select((x, i) => (x, i)).ToDictionary(x => x.x, x => x.i); _n = Integer(); _share = Integer(); _t = Text(); _m = Number(NumberStyle.Frequent, learnedBits: 16); }
    public override int Code<TC>(ref TC c, int _)
    {
        if (!_list) { foreach (var s in _v) Same<TC>(_t.Code(ref c, TC.IsDecoding ? "" : s) == s); return 0; }
        int n = (int)_n.Code(ref c, TC.IsDecoding ? 0 : (ulong)_u.Length); var u = new string[n]; string p = ""; for (int i = 0; i < n; i++) { int k = TC.IsDecoding ? 0 : _u[i].AsSpan().CommonPrefixLength(p); k = (int)_share.Code(ref c, (ulong)k); p = u[i] = p[..k] + _t.Code(ref c, TC.IsDecoding ? "" : _u[i][k..]); }
        foreach (var s in _v) Same<TC>(u[_m.Code(ref c, TC.IsDecoding ? 0 : _at[s], n)] == s); return 0;
    }
}
