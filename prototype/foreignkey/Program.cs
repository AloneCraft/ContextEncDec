using System.Diagnostics; using System.IO.Compression; using System.Numerics; using ContextEncDec; using MemoryPack;

static byte[] Brotli(byte[] d, int q) { var o = new byte[BrotliEncoder.GetMaxCompressedLength(d.Length)]; if (!BrotliEncoder.TryCompress(d, o, out int n, q, 24)) throw new Exception(); return o[..n]; }
static string Code(Random r, string head, int len) { const string a = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; return head + string.Concat(Enumerable.Range(0, len).Select(_ => a[r.Next(a.Length)])); }
static string[] Keys(int n, int seed, string head, int len) { var r = new Random(seed); var s = new HashSet<string>(); while (s.Count < n) s.Add(Code(r, head, len)); return [.. s.Order(StringComparer.Ordinal)]; }

// 境界: n を変えて一様番号と木の番号が往復するか
foreach (int n in new[] { 1, 2, 3, 5, 16, 17, 255, 256, 257, 65535, 65536, 65537, 200000 })
{
    var ks = Enumerable.Range(0, n).Select(i => "k" + i.ToString("000000")).ToArray(); var r = new Random(n);
    var list = new List<string?> { ks[0], ks[^1], null, "ない親", ks[^1], ks[0] }; for (int i = 0; i < 300; i++) list.Add(ks[r.Next(n)]);
    foreach (Way w in Enum.GetValues<Way>()) { var m = new RefColumn(ks, w); if (!ContextCoder.Decode(ContextCoder.Encode(list, m), m).SequenceEqual(list)) throw new Exception($"{n} {w}"); }
}
Console.WriteLine("往復 合格: 親 1〜200,000 件の境界、null、存在しない親を含む");

var customers = Keys(10000, 1, "CUST-", 8); var orders = Keys(100000, 2, "ORD-", 10); var kinds = Keys(12, 3, "KIND-", 6);
var rnd = new Random(7); var cases = new List<(string, string[], List<string?>)>();
cases.Add(("注文→顧客 一様", customers, [.. Enumerable.Range(0, 100000).Select(_ => customers[rnd.Next(10000)])]));
var perm = Enumerable.Range(0, 10000).ToArray(); rnd.Shuffle(perm); var cum = new double[10000]; double z = 0; for (int i = 0; i < 10000; i++) cum[i] = z += 1.0 / (i + 1);
cases.Add(("注文→顧客 常連が多い", customers, [.. Enumerable.Range(0, 100000).Select(_ => { int i = Array.BinarySearch(cum, rnd.NextDouble() * z); return customers[perm[Math.Min(9999, i < 0 ? ~i : i)]]; })]));
var lines = new List<string?>(); foreach (var o in orders) for (int k = rnd.Next(1, 6); k > 0; k--) lines.Add(o);
cases.Add(("明細→注文 親の順に並ぶ", orders, lines));
cases.Add(("商品→分類 親は12件", kinds, [.. Enumerable.Range(0, 100000).Select(_ => kinds[(int)(12 * Math.Pow(rnd.NextDouble(), 2))])]));
foreach (var (name, parents, child) in cases)
{
    var raw = MemoryPackSerializer.Serialize(child); var both = MemoryPackSerializer.Serialize(parents); var joined = both.Concat(raw).ToArray();
    double per(double b) => b * 8 / child.Count;
    Console.WriteLine($"\n{name}  子 {child.Count:N0} 行、親 {parents.Length:N0} 件、log2(親)={Math.Log2(parents.Length):F2} ビット");
    Console.WriteLine($"  MemoryPack {raw.Length:N0} ({per(raw.Length):F2} ビット/行)");
    foreach (int q in new[] { 4, 11 }) { if (q == 11 && raw.Length > 4_000_000) { } int b = Brotli(joined, q).Length - Brotli(both, q).Length; Console.WriteLine($"  Brotli {q} {b:N0} ({per(b):F2})"); }
    { var m = new TextColumn(); var b = ContextCoder.Encode(child, m); if (!ContextCoder.Decode(b, m).SequenceEqual(child)) throw new Exception(); Console.WriteLine($"  Text {b.Length:N0} ({per(b.Length):F2})"); }
    foreach (Way w in Enum.GetValues<Way>())
    {
        var m = new RefColumn(parents, w); var b = ContextCoder.Encode(child, m); if (!ContextCoder.Decode(b, m).SequenceEqual(child)) throw new Exception();
        var t = Stopwatch.StartNew(); b = ContextCoder.Encode(child, m); double e = t.Elapsed.TotalNanoseconds / child.Count; t.Restart(); ContextCoder.Decode(b, m); double d = t.Elapsed.TotalNanoseconds / child.Count;
        Console.WriteLine($"  {w} {b.Length:N0} ({per(b.Length):F2}) 書 {e:F0} ns 読 {d:F0} ns");
    }
}

public enum Way { 一様, 木, 前の行, 組合せ, 組合せ上12けた }
public sealed class TextColumn : ContextModel<List<string?>>
{
    readonly IntModel _n; readonly TextModel _t; public TextColumn() { _n = Integer(); _t = Text(repeats: true); }
    public override List<string?> Code<TC>(ref TC c, List<string?> v)
    { int n = (int)_n.Code(ref c, TC.IsDecoding ? 0 : (ulong)v.Count); var o = TC.IsDecoding ? new List<string?>() : v; for (int i = 0; i < n; i++) { var s = _t.CodeOrNull(ref c, TC.IsDecoding ? null : v[i]); if (TC.IsDecoding) o.Add(s); } return o; }
}
/// 親のキーの一覧は両側が知っている(先に書いた親の表)
public sealed class RefColumn : ContextModel<List<string?>>
{
    readonly string[] _parents; readonly Dictionary<string, int> _numbers = new(StringComparer.Ordinal); readonly Way _way;
    readonly IntModel _n; readonly TextModel _missing; readonly SymbolModel _form, _move; readonly FlagModel _tree; readonly int _bits, _learn; readonly Kept<int> _prev, _last;
    public RefColumn(string[] parents, Way way)
    {
        _parents = parents; _way = way; for (int i = 0; i < parents.Length; i++) _numbers.Add(parents[i], i);
        _bits = 32 - BitOperations.LeadingZeroCount((uint)(parents.Length - 1));
        _n = Integer(); _missing = Text(); _form = Symbols(3); _move = Symbols(3, contexts: 3); _learn = way == Way.組合せ上12けた ? Math.Min(12, _bits) : _bits; _tree = Flag(way is Way.一様 or Way.前の行 ? 1 : 1 << _learn); _prev = Keep(-1); _last = Keep(2);
    }
    int Number<TC>(ref TC c, int v) where TC : struct, IContextCoder, allows ref struct
    {
        int count = _parents.Length;
        if (_way == Way.一様) return (int)c.Uniform((uint)v, (uint)count);
        if (_way == Way.木) return Tree(ref c, v);
        return Move(ref c, v);
    }
    int Tree<TC>(ref TC c, int v) where TC : struct, IContextCoder, allows ref struct
    {
            int count = _parents.Length, p = 0;
            int low = _bits - _learn;
            for (int at = _bits - 1; at >= low; at--)
            {
                int one = (p << 1) + 1;                                       // このけたを 1 にした最小の値が範囲外なら、必ず 0
                if ((long)one << at >= count) { p <<= 1; continue; }
                p = p << 1 | (_tree.Code(ref c, (v >> at & 1) != 0, (1 << (_bits - 1 - at)) + p) ? 1 : 0);
            }
            // 残りの下位は学習せず、範囲だけを使う
            if (low > 0) { int from = p << low; p = from + (int)c.Uniform((uint)(v - from), (uint)Math.Min(1 << low, count - from)); }
            return p;
    }
    int Move<TC>(ref TC c, int v) where TC : struct, IContextCoder, allows ref struct
    {
        int count = _parents.Length;
        int prev = _prev.Value;                                             // 0 = 同じ、1 = 次の親、2 = それ以外
        int move = _move.Code(ref c, v == prev ? 0 : v == prev + 1 ? 1 : 2, _last.Value); _last.Value = move;
        int x = move == 0 ? prev : move == 1 ? prev + 1 : _way == Way.前の行 ? (int)c.Uniform((uint)v, (uint)count) : Tree(ref c, v);
        if ((uint)x >= (uint)count) throw new InvalidDataException("親の番号が範囲外です。");
        _prev.Value = x; return x;
    }
    public override List<string?> Code<TC>(ref TC c, List<string?> v)
    {
        int n = (int)_n.Code(ref c, TC.IsDecoding ? 0 : (ulong)v.Count); var o = TC.IsDecoding ? new List<string?>() : v;
        for (int i = 0; i < n; i++)
        {
            string? s = TC.IsDecoding ? null : v[i]; int number = 0;
            int form = _form.Code(ref c, TC.IsDecoding ? 0 : s is null ? 1 : _numbers.TryGetValue(s, out number) ? 0 : 2);   // 番号、null、親にない値
            if (form == 0) s = _parents[Number(ref c, number)]; else if (form == 2) s = _missing.Code(ref c, s!); else s = null;
            if (TC.IsDecoding) o.Add(s);
        }
        return o;
    }
}
