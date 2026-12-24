using System.Diagnostics; using System.IO.Compression; using ContextEncDec; using MemoryPack;
static byte[] Brotli(byte[] d) { var o = new byte[BrotliEncoder.GetMaxCompressedLength(d.Length)]; if (!BrotliEncoder.TryCompress(d, o, out int n, 11, 24)) throw new Exception(); return o[..n]; }
static void Check(bool ok, string m) { if (!ok) throw new Exception(m); }
static void Throws<E>(Action a, string m) where E : Exception { try { a(); } catch (E) { return; } throw new Exception("例外が出ない: " + m); }

// ---- 1. 番号の部品の確認 ----
foreach (int n in new[] { 0, 1, 2, 3, 16, 17, 4095, 4096, 4097, 65535, 65536, 65537, 150000 })
    foreach (var st in Enum.GetValues<NumberStyle>()) foreach (int bits in new[] { 1, 12, 16 })
    {
        var r = new Random(n); var ks = Enumerable.Range(0, n).Select(i => "k" + i).ToArray(); var ch = new List<string?> { null, "ない親" };
        if (n > 0) { ch.AddRange([ks[0], ks[0]]); if (n > 1) ch.Add(ks[1]); for (int i = 0; i < 200; i++) ch.Add(ks[r.Next(n)]); ch.Add(ks[^1]); ch.Add(ks[^1]); }
        if (st == NumberStyle.Ascending) ch = [.. ch.OrderBy(x => x is null || x[0] != 'k' ? -1 : int.Parse(x[1..]))];
        var data = new Family(ks, ch); var m = new FamilyContext(st, bits);
        ContextCoder.Verify(data, m, (a, b) => a.Parents.SequenceEqual(b.Parents) && a.Children.SequenceEqual(b.Children));
    }
{
    var ids = new int?[] { 5, null, 9, 5, 77 }; var m = new IntChild(); ContextCoder.Verify(ids, m, (a, b) => a.SequenceEqual(b));
    Throws<InvalidOperationException>(() => ContextCoder.Encode(new Family(["a", "a"], []), new FamilyContext(NumberStyle.Even, 12)), "重なったキー");
    // Stream を分け、親→子の順。件数がずれたら例外
    var ks = Enumerable.Range(0, 5000).Select(i => "key" + i).ToArray(); var r = new Random(1); var ch = Enumerable.Range(0, 20000).Select(_ => ks[r.Next(5000)]).ToArray();
    var ms = new MemoryStream(); var pm = new ParentRow(); var cm = new ChildRow(pm.Ids);
    using (var w = new ContextStreamWriter<string>(ms, pm)) { w.WriteBlock(ks.AsSpan(0, 3000)); w.WriteBlock(ks.AsSpan(3000)); w.Complete(); } long cut = ms.Position;
    using (var w = new ContextStreamWriter<string>(ms, cm)) { w.WriteBlock(ch.AsSpan(0, 7000)); w.WriteBlock(ch.AsSpan(7000)); w.Complete(); }
    ms.Position = 0; var pr = new ParentRow(); var cr = new ChildRow(pr.Ids); var a = new List<string>(); var b = new List<string>();
    var r1 = new ContextStreamReader<string>(ms, pr); while (r1.ReadBlock(a)) { } Check(ms.Position == cut, "境目"); var r2 = new ContextStreamReader<string>(ms, cr); while (r2.ReadBlock(b)) { }
    Check(a.SequenceEqual(ks) && b.SequenceEqual(ch), "Stream");
    ms.Position = 0; pr = new ParentRow(); cr = new ChildRow(pr.Ids); r1 = new(ms, pr); r1.ReadBlock(a); ms.Position = cut; r2 = new(ms, cr); Throws<InvalidDataException>(() => r2.ReadBlock(b), "親の件数違い");
    // 壊れた入力
    var fam = new Family(ks[..300], ch[..300].Select(x => (string?)ks[Array.IndexOf(ks, x) % 300]).ToArray()); int other = 0;
    foreach (var st in Enum.GetValues<NumberStyle>()) { if (st == NumberStyle.Ascending) fam = fam with { Children = [.. fam.Children.OrderBy(x => Array.IndexOf(ks, x))] }; var m2 = new FamilyContext(st, 12); var enc = ContextCoder.Encode(fam, m2); var rr = new Random(3); for (int i = 0; i < 1500; i++) { var x = enc.ToArray(); x[rr.Next(x.Length)] ^= (byte)(1 << rr.Next(8)); try { ContextCoder.Decode(x, m2); other++; } catch (InvalidDataException) { } } }
    Console.WriteLine($"部品の確認 合格(壊した 6,000 件はすべて、別の値 {other} 件か InvalidDataException)");
}

// ---- 2. 店のデータ ----
var g = new Random(42); const string abc = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; string Rnd(string h, int n) => h + string.Concat(Enumerable.Range(0, n).Select(_ => abc[g.Next(32)]));
string[] Unique(int n, Func<string> f) { var s = new HashSet<string>(); while (s.Count < n) s.Add(f()); return [.. s]; }
int C = 20000, P = 5000, O = 100000; var cust = Unique(C, () => Rnd("CUST-", 8)); Array.Sort(cust, StringComparer.Ordinal); var prod = Unique(P, () => Rnd("P-", 6)); Array.Sort(prod, StringComparer.Ordinal);
var price = prod.Select(_ => g.Next(1, 500) * 10 + g.Next(10)).ToArray();
int[] addrCount = cust.Select(_ => 1 + (int)(4 * Math.Pow(g.NextDouble(), 2))).ToArray(), addrStart = new int[C]; for (int i = 1; i < C; i++) addrStart[i] = addrStart[i - 1] + addrCount[i - 1]; int A = addrCount.Sum();
Func<int> Zipf(int n) { var perm = Enumerable.Range(0, n).ToArray(); g.Shuffle(perm); var cum = new double[n]; double z = 0; for (int i = 0; i < n; i++) cum[i] = z += 1.0 / (i + 20); return () => { int i = Array.BinarySearch(cum, g.NextDouble() * z); return perm[Math.Min(n - 1, i < 0 ? ~i : i)]; }; }
var pickC = Zipf(C); var pickP = Zipf(P); var seqId = new string[O]; int no = 1000000; for (int i = 0; i < O; i++) { no += g.Next(10) < 9 ? 1 : g.Next(2, 6); seqId[i] = "ORD-" + no.ToString("00000000"); }
var rndId = Unique(O, () => Rnd("ORD-", 10)); var oc = new int[O]; var oa = new int[O]; for (int i = 0; i < O; i++) { oc[i] = pickC(); oa[i] = g.Next(10) < 7 ? 0 : g.Next(addrCount[oc[i]]); }
var L = new List<(int o, int line, int p, int q, int price, int total)>(); for (int o = 0; o < O; o++) { int k = g.Next(1, 6); for (int l = 1; l <= k; l++) { int p = pickP(), q = 1 + (int)(5 * Math.Pow(g.NextDouble(), 3)), pr = g.Next(100) < 95 ? price[p] : price[p] * 9 / 10; L.Add((o, l, p, q, pr, q * pr)); } }
Console.WriteLine($"顧客 {C:N0}、住所 {A:N0}、商品 {P:N0}、注文 {O:N0}、明細 {L.Count:N0}");
var shuffled = L.ToArray(); g.Shuffle(shuffled);
static void Show(string name, long bytes, int rows) => Console.WriteLine($"  {name,-34} {bytes,10:N0} バイト {bytes * 8.0 / rows,7:F3} ビット/行");
static long Size(Column m) { var b = ContextCoder.Encode(0, m); ContextCoder.Decode(b, m); return b.Length; }

Console.WriteLine("主キーの文字列");
foreach (var (n, k) in new[] { ("連番", seqId), ("乱数", rndId) })
{
    var mix = k.ToArray(); g.Shuffle(mix); var sorted = k.Order(StringComparer.Ordinal).ToArray();
    Show(n + " MemoryPack", MemoryPackSerializer.Serialize(k).Length, O); Show(n + " 並べて Brotli 11", Brotli(MemoryPackSerializer.Serialize(sorted)).Length, O);
    Show(n + " 順不同 Text", Size(new TextKeys(mix, 0)), O); Show(n + " 並べて Text", Size(new TextKeys(sorted, 0)), O); Show(n + " 並べて 共通の先頭を省く", Size(new TextKeys(sorted, 1)), O); if (n == "連番") Show(n + " 並べて 末尾の数の差", Size(new TextKeys(sorted, 2)), O);
}
Console.WriteLine("明細→注文"); int N = L.Count;
var runs = L.Select(x => x.o).ToArray(); var gaps = L.Where(x => x.o % 10 >= 3).Select(x => x.o).ToArray();
foreach (var (n, v) in new[] { ("順不同", shuffled.Select(x => x.o).ToArray()), ("並べて", runs), ("並べて 3割の注文に明細なし", gaps) })
    foreach (var st in Enum.GetValues<NumberStyle>()) if (n != "順不同" || st != NumberStyle.Ascending) Show($"{n} {st}", Size(new Numbers(v, _ => O, O, st, 16)), v.Length);
Console.WriteLine("  親が必ずあると決めた場合と、逃げ道を残した場合の差(上は逃げ道なし)");
Show("並べて Ascending 逃げ道あり", Size(new Numbers(runs, _ => O, O, NumberStyle.Ascending, 16, form: true)), N);
Console.WriteLine("明細の行番号"); Show("そのまま", Size(new Lines(L, 0)), N); Show("同じ注文なら前+1", Size(new Lines(L, 1)), N);
Console.WriteLine("注文→顧客"); foreach (var st in new[] { NumberStyle.Even, NumberStyle.Frequent, NumberStyle.Runs }) Show(st.ToString(), Size(new Numbers(oc, _ => C, C, st, 16)), O); Show("顧客順に並べて Ascending", Size(new Numbers([.. oc.Order()], _ => C, C, NumberStyle.Ascending, 16)), O);
Console.WriteLine("注文→住所"); var global = oc.Select((x, i) => addrStart[x] + oa[i]).ToArray();
Show("全住所から Even", Size(new Numbers(global, _ => A, A, NumberStyle.Even, 16)), O); Show("全住所から Frequent", Size(new Numbers(global, _ => A, A, NumberStyle.Frequent, 16)), O);
Show("その顧客の住所から Even", Size(new Numbers(oa, i => addrCount[oc[i]], 4, NumberStyle.Even, 12)), O); Show("その顧客の住所から Frequent", Size(new Numbers(oa, i => addrCount[oc[i]], 4, NumberStyle.Frequent, 12, byCount: true)), O);
Console.WriteLine("明細→商品"); foreach (var st in new[] { NumberStyle.Even, NumberStyle.Frequent }) Show(st.ToString(), Size(new Numbers([.. L.Select(x => x.p)], _ => P, P, st, 16)), N);
Console.WriteLine("明細の単価と金額"); Show("単価 そのまま", Size(new Guess([.. L.Select(x => x.price)], null)), N); Show("単価 商品の単価と比べる", Size(new Guess([.. L.Select(x => x.price)], [.. L.Select(x => price[x.p])])), N);
Show("金額 そのまま", Size(new Guess([.. L.Select(x => x.total)], null)), N); Show("金額 計算と比べる", Size(new Guess([.. L.Select(x => x.total)], [.. L.Select(x => x.price * x.q)])), N);
Show("数量", Size(new Guess([.. L.Select(x => x.q)], null)), N);
Console.WriteLine("既知の親の表(キー+住所の件数)"); long ck = Size(new TextKeys(cust, 1)), pk = Size(new TextKeys(prod, 1)), ac = Size(new Guess(addrCount, null)), pp = Size(new Guess(price, null)); Show("顧客のキー", ck, C); Show("商品のキー", pk, P); Show("住所の件数", ac, C); Show("商品の単価", pp, P);
foreach (var (n, id) in new[] { ("連番の注文", seqId), ("乱数の注文", rndId) })
{
    var pack = MemoryPackSerializer.Serialize(cust).Concat(MemoryPackSerializer.Serialize(prod.Zip(price).Select(x => new Prod { Id = x.First, Price = x.Second }).ToArray()))
        .Concat(MemoryPackSerializer.Serialize(cust.SelectMany((x, i) => Enumerable.Range(1, addrCount[i]).Select(j => new Addr { C = x, No = j })).ToArray()))
        .Concat(MemoryPackSerializer.Serialize(id.Select((x, i) => new Ord { Id = x, C = cust[oc[i]], No = oa[i] + 1 }).ToArray())).Concat(MemoryPackSerializer.Serialize(L.Select(x => new Lin { O = id[x.o], Line = x.line, P = prod[x.p], Q = x.q, Price = x.price, Total = x.total }).ToArray())).ToArray();
    var t = Stopwatch.StartNew(); Show(n + " 全体 MemoryPack", pack.Length, N); Show(n + " 全体 Brotli 11", Brotli(pack).Length, N);
}

public record Family(string[] Parents, IReadOnlyList<string?> Children);
public sealed class FamilyContext : ContextModel<Family>
{
    readonly IntModel _n; readonly TextModel _key, _other; readonly KeyNumbers<string> _keys; readonly ReferenceModel<string> _ref;
    public FamilyContext(NumberStyle s, int bits) { _n = Integer(); _key = Text(); _other = Text(); _keys = Keys<string>(100000); _ref = Reference(_keys, s, learnedBits: bits); }
    public override Family Code<TC>(ref TC c, Family v)
    {
        int n = (int)_n.Code(ref c, TC.IsDecoding ? 0 : (ulong)v.Parents.Length); var ps = new List<string>(); for (int i = 0; i < n; i++) { var k = _key.Code(ref c, TC.IsDecoding ? "" : v.Parents[i]); _keys.Add(ref c, k); ps.Add(k); }
        n = (int)_n.Code(ref c, TC.IsDecoding ? 0 : (ulong)v.Children.Count); var cs = new List<string?>(); for (int i = 0; i < n; i++) { string? k = TC.IsDecoding ? null : v.Children[i]; if (!_ref.TryCode(ref c, ref k)) k = _other.Code(ref c, k!); cs.Add(k); }
        return new([.. ps], cs);
    }
}
public sealed class IntChild : ContextModel<int?[]>
{
    readonly IntModel _n, _x; readonly KeyNumbers<int> _keys; readonly ReferenceModel<int> _ref; public IntChild() { _n = Integer(); _x = Integer(); _keys = Keys<int>(); _ref = Reference(_keys, NumberStyle.Frequent); }
    public override int?[] Code<TC>(ref TC c, int?[] v) { for (int i = 0; i < 10; i++) _keys.Add(ref c, i); int n = (int)_n.Code(ref c, (ulong)v.Length); var o = new int?[n]; for (int i = 0; i < n; i++) { int? k = TC.IsDecoding ? null : v[i]; if (!_ref.TryCode(ref c, ref k)) k = (int)_x.CodeSigned(ref c, k ?? 0); o[i] = k; } return o; }
}
public sealed class ParentRow : ContextModel<string> { readonly TextModel _t; public readonly KeyNumbers<string> Ids; public ParentRow() { _t = Text(); Ids = Keys<string>(); } public override string Code<TC>(ref TC c, string v) { var k = _t.Code(ref c, v); Ids.Add(ref c, k); return k; } }
public sealed class ChildRow : ContextModel<string> { readonly ReferenceModel<string> _r; readonly TextModel _t; public ChildRow(KeyNumbers<string> ids) { _r = Reference(ids); _t = Text(); } public override string Code<TC>(ref TC c, string v) { string? k = v; return _r.TryCode(ref c, ref k) ? k! : _t.Code(ref c, k!); } }

/// 1 列だけを書く。復号では、書いた列と 1 件ずつ比べる
public abstract class Column : ContextModel<int> { protected static void Same<TC>(bool ok) where TC : struct, IContextCoder, allows ref struct { if (TC.IsDecoding && !ok) throw new Exception("復号の結果が違う"); } }
public sealed class Numbers : Column
{
    readonly int[] _v; readonly Func<int, int> _count; readonly NumberModel _m; readonly SymbolModel _form; readonly bool _useForm, _by;
    public Numbers(int[] v, Func<int, int> count, int max, NumberStyle s, int bits, bool form = false, bool byCount = false) { _v = v; _count = count; _by = byCount; _m = Number(s, byCount ? max + 1 : 1, bits); _form = Symbols(3); _useForm = form; }
    public override int Code<TC>(ref TC c, int _) { for (int i = 0; i < _v.Length; i++) { if (_useForm) _form.Code(ref c, 0); int n = _count(i); int x = _m.Code(ref c, TC.IsDecoding ? 0 : _v[i], n, _by ? n : 0); Same<TC>(x == _v[i]); } return 0; }
}
public sealed class Lines : Column
{
    readonly List<(int o, int line, int p, int q, int price, int total)> _rows; readonly int _way; readonly IntModel _i;
    public Lines(List<(int o, int line, int p, int q, int price, int total)> rows, int way) { _rows = rows; _way = way; _i = Integer(); }
    public override int Code<TC>(ref TC c, int _)
    {
        int prevO = -1, prev = 0;
        foreach (var r in _rows) { int guess = _way == 0 ? 0 : r.o == prevO ? prev + 1 : 1; int x = guess + (int)_i.CodeSigned(ref c, TC.IsDecoding ? 0 : r.line - guess); Same<TC>(x == r.line); prevO = r.o; prev = x; }
        return 0;
    }
}
public sealed class Guess : Column
{
    readonly int[] _v; readonly int[]? _g; readonly FlagModel _same; readonly IntModel _i; public Guess(int[] v, int[]? g) { _v = v; _g = g; _same = Flag(); _i = Integer(); }
    public override int Code<TC>(ref TC c, int _) { for (int i = 0; i < _v.Length; i++) { int x; if (_g is not null && _same.Code(ref c, !TC.IsDecoding && _v[i] == _g[i])) x = _g[i]; else x = (int)_i.Code(ref c, TC.IsDecoding ? 0 : (ulong)_v[i]); Same<TC>(x == _v[i]); } return 0; }
}
public sealed class TextKeys : Column
{
    readonly string[] _v; readonly int _way; readonly TextModel _t; readonly IntModel _share, _delta; readonly FlagModel _next;
    public TextKeys(string[] v, int way) { _v = v; _way = way; _t = Text(); _share = Integer(); _delta = Integer(); _next = Flag(); }
    static bool Split(string s, out string head, out long n) { int i = s.Length; while (i > 0 && s.Length - i < 18 && char.IsAsciiDigit(s[i - 1])) i--; head = s[..i]; return long.TryParse(s.AsSpan(i), out n); }
    public override int Code<TC>(ref TC c, int _)
    {
        string prev = ""; foreach (var s in _v)
        {
            string x; if (_way == 0) x = _t.Code(ref c, TC.IsDecoding ? "" : s);
            else
            {
                long d = 0; bool num = false; string h = ""; long pn = 0; int w = 0;
                if (_way == 2) { bool ok = Split(prev, out h, out pn); w = prev.Length - h.Length; num = _next.Code(ref c, !TC.IsDecoding && ok && Split(s, out var h2, out d) && h2 == h && s.Length == prev.Length && d > pn); }
                if (num) x = h + (pn + 1 + (long)_delta.Code(ref c, TC.IsDecoding ? 0 : (ulong)(d - pn - 1))).ToString(new string('0', w));
                else { int k = TC.IsDecoding ? 0 : s.AsSpan().CommonPrefixLength(prev); k = (int)_share.Code(ref c, (ulong)k); x = prev[..k] + _t.Code(ref c, TC.IsDecoding ? "" : s[k..]); }
            }
            Same<TC>(x == s); prev = x;
        }
        return 0;
    }
}
[MemoryPackable] public partial class Prod { public string Id = ""; public int Price; }
[MemoryPackable] public partial class Addr { public string C = ""; public int No; }
[MemoryPackable] public partial class Ord { public string Id = "", C = ""; public int No; }
[MemoryPackable] public partial class Lin { public string O = ""; public int Line; public string P = ""; public int Q, Price, Total; }
