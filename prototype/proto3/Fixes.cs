using System.Buffers; using System.Diagnostics; using ContextEncDec; using Demo; using MemoryPack; using ApexPack;
[MemoryPackable, Packable] public partial class FxPlain { [ContextPack<List<Sale>, ListContext<Sale, SaleContext>>] [Formatter(typeof(ApexContextFormatter<List<Sale>, ListContext<Sale, SaleContext>>))] public List<Sale>? Sales { get; set; } public int Checksum { get; set; } }
[MemoryPackable, Packable] public partial class FxPrior { [ContextPack<List<Sale>, FxSales2>] [Formatter(typeof(ApexContextFormatter<List<Sale>, FxSales2>))] public List<Sale>? Sales { get; set; } public int Checksum { get; set; } }
[MemoryPackable, Packable] public partial class FxPrior3 { [ContextPack<List<Sale>, FxSales3>] [Formatter(typeof(ApexContextFormatter<List<Sale>, FxSales3>))] public List<Sale>? Sales { get; set; } public int Checksum { get; set; } }
[MemoryPackable, Packable] public partial class FxZero { [ContextPack<List<Sale>, FxPlanZero>] [Formatter(typeof(ApexContextFormatter<List<Sale>, FxPlanZero>))] public List<Sale>? Sales { get; set; } }
[MemoryPackable, Packable] public partial class FxBroken { [ContextPack<List<Sale>, FxBrokenPrior>] [Formatter(typeof(ApexContextFormatter<List<Sale>, FxBrokenPrior>))] public List<Sale>? Sales { get; set; } }
[MemoryPackable, Packable] public partial class FxText { [ContextPack<string, FxWord>] [Formatter(typeof(ApexContextFormatter<string, FxWord>))] public string? V { get; set; } }
[MemoryPackable, Packable] public partial class FxSoon { [ContextPack<List<Sale>, FxReadAhead>] [Formatter(typeof(ApexContextFormatter<List<Sale>, FxReadAhead>))] public List<Sale>? Sales { get; set; } public int Checksum { get; set; } }
public sealed class FxSales2 : ListContext<Sale, SaleContext> { public static byte[] Learned = []; protected override ReadOnlySpan<byte> Prior => Learned; public override byte Plan => 2; public override ContextModel<List<Sale>>? ForPlan(byte plan) => plan == 1 ? new ListContext<Sale, SaleContext>() : null; }
public sealed class FxSales3 : ListContext<Sale, SaleContext> { public static byte[] Learned = []; protected override ReadOnlySpan<byte> Prior => Learned; public override byte Plan => 3; public override ContextModel<List<Sale>>? ForPlan(byte plan) => plan switch { 1 => new ListContext<Sale, SaleContext>(), 2 => new FxSales2(), _ => null }; }
public sealed class FxReadAhead : ListContext<Sale, SaleContext> { public override ContextModel<List<Sale>>? ForPlan(byte plan) => plan == 2 ? new FxSales2() : null; }
public sealed class FxPlanZero : ListContext<Sale, SaleContext> { public override byte Plan => 0; }
public sealed class FxPlan253 : ListContext<Sale, SaleContext> { public override byte Plan => 253; }
public sealed class FxWrongFor : ListContext<Sale, SaleContext> { public override byte Plan => 5; public override ContextModel<List<Sale>>? ForPlan(byte plan) => new ListContext<Sale, SaleContext>(); }
public sealed class FxBrokenPrior : ListContext<Sale, SaleContext> { public static byte[] Learned = []; protected override ReadOnlySpan<byte> Prior => Learned; }
public sealed class FxWord : ContextModel<string> { readonly TextModel _t; public FxWord() => _t = Text(); public override string Code<TC>(ref TC c, string v) => _t.Code(ref c, v); }
public sealed class FxTwo : ContextModel<(string, string)> { public FxTwo() { var w = new FxWord(); Child(w); Child(w); } public override (string, string) Code<TC>(ref TC c, (string, string) v) => v; }
public sealed class FxArray(bool list) : ContextModel<int[]>
{
    IntModel _count, _sample; public FxArray Init() { _count = Integer(); _sample = Integer(contexts: 4); return this; }
    public override int[] Code<TCoder>(ref TCoder c, int[] v)
    {
        long n = (long)_count.Code(ref c, (ulong)v.Length); c.Reserve(n, sizeof(int)); int prev = 0;
        if (!list) { int[] s = TCoder.IsDecoding ? new int[n] : v; for (int i = 0; i < s.Length; i++) { int x = prev + (int)_sample.CodeSigned(ref c, s[i] - prev, context: Math.Min(i, 3)); if (TCoder.IsDecoding) s[i] = x; prev = x; } return s; }
        var read = new List<int>();
        for (int i = 0; i < n; i++) { int x = prev + (int)_sample.CodeSigned(ref c, TCoder.IsDecoding ? 0 : v[i] - prev, context: Math.Min(i, 3)); if (TCoder.IsDecoding) read.Add(x); prev = x; }
        return TCoder.IsDecoding ? read.ToArray() : v;
    }
}
public sealed class FxMap : ContextModel<long[]> { readonly IntModel _n, _x; readonly KeptMap<long, int> _m; public FxMap() { _n = Integer(); _x = Integer(2); _m = KeepMap<long, int>(); } public override long[] Code<TC>(ref TC c, long[] v) { int n = (int)_n.Code(ref c, (ulong)v.Length); c.Reserve(n, 8); var a = TC.IsDecoding ? new long[n] : v; for (int i = 0; i < n; i++) { long x = _x.CodeSigned(ref c, a[i]); if (TC.IsDecoding) a[i] = x; bool k = _m.TryGet(x, out _); _m.Set(x, i); } return a; } }
public sealed class FxLeak : ContextModel<Sale> { readonly SaleContext _in; readonly KeptMap<string, int> _l; public FxLeak() { _in = Child(new SaleContext()); _l = KeepMap<string, int>(); } public override Sale Code<TC>(ref TC c, Sale v) { _l.TryGet(v.Item, out _); return _in.Code(ref c, v); } }
public sealed class FxCap : ContextModel<int[]> { public readonly KeptMap<int, int> M; readonly IntModel _n; public FxCap() { _n = Integer(); M = KeepMap<int, int>(2); } public override int[] Code<TC>(ref TC c, int[] v) => v; }

static class Fixes
{
    static int s_bad; static void Is(bool ok, string what) { if (!ok) s_bad++; Console.WriteLine($"{(ok ? "合格" : "★失敗")} {what}"); }
    static string Try(Action f) { try { f(); return "例外なし"; } catch (Exception e) { return $"{e.GetType().Name}: {e.Message}"; } }
    static byte[] Mp<T>(T v) => MemoryPackSerializer.Serialize(v); static T Mp<T>(byte[] b) => MemoryPackSerializer.Deserialize<T>(b)!;
    static byte[] Ap<T>(T v) => Serializer.Serialize(v); static T Ap<T>(byte[] b) => Serializer.Deserialize<T>(b);
    public static void Run()
    {
        var list = () => new ListContext<Sale, SaleContext>(); var sales = Samples.MakeSales(300);
        var messages = Enumerable.Range(0, 2000).Select(i => Samples.MakeSales(3, 5000 + i, 1000 + i)).ToList(); var other = Enumerable.Range(0, 500).Select(i => Samples.MakeSales(3, 9000 + i, 7000 + i)).ToList();
        FxSales2.Learned = ContextCoder.Train(messages, list()); FxSales3.Learned = ContextCoder.Train(other, list());
        // 計画番号と事前学習
        int ok = 0; for (int i = 0; i < 300; i++)
        {
            var s = Samples.MakeSales(3, 20000 + i); var p1 = new FxPlain { Sales = s, Checksum = 7 }; var p2 = new FxPrior { Sales = s, Checksum = 7 };
            bool A(List<Sale>? x, int k) => x!.SequenceEqual(s) && k == 7;
            var a = Mp<FxPrior>(Mp(p1)); var b = Mp<FxPrior3>(Mp(p1)); var c = Mp<FxPrior3>(Mp(p2)); var d = Ap<FxPrior>(Ap(p1)); var e = Ap<FxPrior3>(Ap(p1)); var f = Ap<FxPrior3>(Ap(p2)); var g = Mp<FxSoon>(Mp(p2)); var h = Ap<FxSoon>(Ap(p2)); var j = Mp<FxPlain>(Mp(new FxSoon { Sales = s, Checksum = 7 }));
            if (A(a.Sales, a.Checksum) && A(b.Sales, b.Checksum) && A(c.Sales, c.Checksum) && A(d.Sales, d.Checksum) && A(e.Sales, e.Checksum) && A(f.Sales, f.Checksum) && A(g.Sales, g.Checksum) && A(h.Sales, h.Checksum) && A(j.Sales, j.Checksum)) ok++;
        }
        Is(ok == 300, $"学習なし(1)・学習(2)・学習し直し(3)のデータを新しい型で読む。先に読めるようにする版も。 {ok}/300");
        Console.WriteLine("  計画 0: " + Try(() => Mp(new FxZero { Sales = sales })) + " / " + Try(() => Ap(new FxZero { Sales = sales })));
        Is(Try(() => Mp(new FxZero { Sales = sales })).StartsWith("InvalidOperation") && Try(() => Ap(new FxZero { Sales = sales })).StartsWith("InvalidOperation") && Try(() => ContextCoder.Encode(sales, new FxPlan253())).StartsWith("InvalidOperation"), "計画番号 0 と 253 は、書く前に例外");
        var raw = Mp(new FxPlain { Sales = sales }); int at = Array.IndexOf(raw, (byte)1, 1); var bad = raw.ToArray(); bad[at] = 253; Is(Try(() => Mp<FxPlain>(bad)).StartsWith("InvalidData"), "番号 253 を読むと例外: " + Try(() => Mp<FxPlain>(bad)));
        Is(Try(() => new FxWrongFor().Select(3)).StartsWith("InvalidOperation"), "ForPlan が違う番号のモデルを返す: " + Try(() => new FxWrongFor().Select(3)));
        // 壊れた事前学習
        FxBrokenPrior.Learned = FxSales2.Learned[..^3]; int same = 0; string first = Try(() => Mp(new FxBroken { Sales = sales })); for (int i = 0; i < 20; i++) if (Try(() => Mp(new FxBroken { Sales = sales })) == first && Try(() => Ap(new FxBroken { Sales = sales })).StartsWith("InvalidData")) same++;
        Is(first.StartsWith("InvalidData") && same == 20, $"切れた事前学習は、何回呼んでも同じ例外: {first}");
        var keep = list(); keep.LoadPrior(FxSales2.Learned); ulong id = keep.Fingerprint; int refused = 0; for (int cut = 0; cut < FxSales2.Learned.Length; cut++) if (Try(() => keep.LoadPrior(FxSales2.Learned.AsSpan(0, cut).ToArray())).StartsWith("InvalidData")) refused++;
        Is(refused == FxSales2.Learned.Length && keep.Fingerprint == id && ContextCoder.Decode(ContextCoder.Encode(sales, keep), list().With(FxSales2.Learned)).SequenceEqual(sales), $"読込みに失敗しても、呼ぶ前の状態のまま({refused} 通りの切断)");
        var again = list(); again.LoadPrior(FxSales3.Learned); ContextCoder.Encode(sales, again); again.LoadPrior(FxSales2.Learned); Is(again.Fingerprint == id, "別の事前学習を読んだ後に読み直しても、同じ指紋");
        int crashed = 0; var rnd = new Random(1); for (int i = 0; i < 20000; i++) { var x = FxSales2.Learned.ToArray(); for (int k = rnd.Next(1, 4); k > 0; k--) x[rnd.Next(x.Length)] = (byte)rnd.Next(256); string r = Try(() => list().LoadPriorOnly(x)); if (r != "例外なし" && !r.StartsWith("InvalidData")) { crashed++; Console.WriteLine(r); } }
        Is(crashed == 0, "無作為に壊した事前学習 2 万件で、想定外の例外なし");
        // 学習と文字列
        var w1 = new FxWord(); var words = Enumerable.Repeat("\uD800", 20).Concat(Enumerable.Repeat("りんご", 20)).ToList(); var prior = ContextCoder.Train(words, w1); var w2 = new FxWord(); w2.LoadPrior(prior);
        Is(w1.Fingerprint == w2.Fingerprint && ContextCoder.Decode(ContextCoder.Encode("\uD800", w1), w2) == "\uD800" && ContextCoder.Decode(ContextCoder.Encode("りんご", w1), w2) == "りんご", "壊れたサロゲートを学習に含めても、学習した側と読み込んだ側が一致");
        foreach (int conf in new[] { 0, 1, 3, 31 }) { var t1 = new ListContext<Sale, SaleContext>(); var pr = ContextCoder.Train(Enumerable.Repeat(sales, 700).ToList(), t1, conf); var t2 = list(); t2.LoadPrior(pr); if (t1.Fingerprint != t2.Fingerprint) Is(false, $"開始回数 {conf} で指紋が違う"); }
        Is(true, "開始回数 0・1・3・31 で、学習した側と読み込んだ側の指紋が一致");
        // Stream の専有
        foreach (var (name, use) in new (string, Action<SaleContext>)[] { ("Encode", m => ContextCoder.Encode(sales[0], m)), ("子として使う", m => ContextCoder.Encode(sales, new ListContext<Sale>(m))), ("別の書込み器", m => new ContextStreamWriter<Sale>(new MemoryStream(), m)) })
        { var m = new SaleContext(); var st = new MemoryStream(); var wr = new ContextStreamWriter<Sale>(st, m); wr.WriteBlock(sales.ToArray()); use(m); Is(Try(() => wr.WriteBlock(sales.ToArray())).StartsWith("InvalidOperation"), $"書込み中に {name}: 次の塊で例外"); }
        { var m = new SaleContext(); var st = new MemoryStream(); var wr = new ContextStreamWriter<Sale>(st, m); wr.WriteBlock(sales.ToArray()); _ = m.Fingerprint; wr.WriteBlock(sales.ToArray()); wr.Complete(); st.Position = 0; var all = new List<Sale>(); var rm = new SaleContext(); var rd = new ContextStreamReader<Sale>(st, rm); while (rd.ReadBlock(all)) { } Is(all.Count == 600 && all.Take(300).SequenceEqual(sales), "指紋を読んでも、学習の状態は変わらない");
          st.Position = 0; rd = new(st, rm); all.Clear(); rd.ReadBlock(all); ContextCoder.Encode(sales[0], rm); Is(Try(() => rd.ReadBlock(all)).StartsWith("InvalidOperation"), "読込み中にほかで使う: 次の塊で例外"); }
        { var m = new SaleContext(); var st = new MemoryStream(); long[] pos = new long[4]; using (var wr = new ContextStreamWriter<Sale>(st, m, independentBlocks: true)) { for (int i = 0; i < 4; i++) { pos[i] = st.Position; wr.WriteBlock(sales.Skip(i * 50).Take(50).ToArray()); } wr.Complete(); } st.Position = 0; var rd = new ContextStreamReader<Sale>(st, new SaleContext()); st.Position = pos[2]; var got = new List<Sale>(); rd.ReadBlock(got); Is(got.SequenceEqual(sales.Skip(100).Take(50)), "独立の塊: 見出しを読んでから 3 番目の塊へ移って読める"); }
        // 事前学習を Stream で使う
        { var blocks = Enumerable.Range(0, 200).Select(i => Samples.MakeSales(100, 700 + i, 1000 + 100 * i)).ToList(); var lt = ContextCoder.Train(blocks, list()); SaleContext Item() { var it = new SaleContext(); new ListContext<Sale>(it).LoadPrior(lt); return it; }
          long Size(SaleContext m, bool ind) { var st = new MemoryStream(); using var wr = new ContextStreamWriter<Sale>(st, m, ind); foreach (var b in Samples.MakeSales(1000, 77, 50000).Chunk(100)) wr.WriteBlock(b); wr.Complete(); st.Position = 0; var rd = new ContextStreamReader<Sale>(st, m == null ? null! : Size2(m)); var all = new List<Sale>(); while (rd.ReadBlock(all)) { } return all.SequenceEqual(Samples.MakeSales(1000, 77, 50000)) ? st.Length : -1; SaleContext Size2(SaleContext x) => x.Fingerprint == Item().Fingerprint ? Item() : new SaleContext(); }
          Console.WriteLine($"  Stream 1000 件を 100 件ずつ: 学習なし {Size(new SaleContext(), false)} / 事前学習 {Size(Item(), false)}  独立の塊: 学習なし {Size(new SaleContext(), true)} / 事前学習 {Size(Item(), true)}"); }
        // そのほか
        Is(Try(() => new FxTwo()).StartsWith("ArgumentException"), "同じモデルを 2 回 Child に渡すと例外");
        Is(Try(() => ContextCoder.Verify(sales, new ListContext<Sale, FxLeak>(), (a, b) => a.SequenceEqual(b))).Contains("v のメンバー"), "Verify: " + Try(() => ContextCoder.Verify(sales, new ListContext<Sale, FxLeak>(), (a, b) => a.SequenceEqual(b))));
        { var cap = new FxCap(); cap.Reset(); cap.M.Set(1, 1); cap.M.Set(2, 2); cap.M.Set(1, 9); bool before = cap.M.TryGet(2, out _); cap.M.Set(3, 3); Is(before && !cap.M.TryGet(1, out _) && !cap.M.TryGet(2, out _) && cap.M.TryGet(3, out _), "KeepMap: 上書きでは忘れない。超えたら最後の 1 件だけ残る"); }
        { var arr = Enumerable.Range(0, 5000).Select(i => i * 3 % 97 - 40).ToArray(); var a = new FxArray(false).Init(); var b = new FxArray(true).Init(); bool eq = true; foreach (int n in new[] { 0, 1, 2, 5, 1024, 5000 }) { var x = ContextCoder.Encode(arr[..n], a); eq &= x.AsSpan().SequenceEqual(ContextCoder.Encode(arr[..n], b)) && ContextCoder.Decode(x, b).SequenceEqual(arr[..n]); }
          long Cost(FxArray m) { long g = GC.GetAllocatedBytesForCurrentThread(); Try(() => ContextCoder.Decode([0xFC, 0, 0, 0, 0], m)); return GC.GetAllocatedBytesForCurrentThread() - g; } Console.WriteLine($"  5 バイトの壊れた入力での確保: 一度に確保する書き方 {Cost(a):N0} B / List に足す書き方 {Cost(b):N0} B"); Is(eq && Cost(b) < 100_000, "配列を List に足す書き方: 同じバイト列で往復"); }
        { long[] evil = Enumerable.Range(0, 16000).Select(i => (long)i << 32 | (uint)i).ToArray(), plain = Enumerable.Range(0, 16000).Select(i => i * 7919L).ToArray(); var m = new FxMap(); double T(long[] x) { ContextCoder.Encode(x, m); var sw = Stopwatch.StartNew(); ContextCoder.Encode(x, m); return sw.Elapsed.TotalMilliseconds; } double te = T(evil), tp = T(plain); Is(te < tp * 5 + 5, $"同じハッシュ値になる鍵 16,000 件 {te:F1} ms / 普通の鍵 {tp:F1} ms"); }
        { string big = new('a', 11_000_000); var x = Ap(new FxText { V = big }); Is(Serializer.DeserializeSafe<FxText>(x, SecurityOptions.Default).V == big, "1,100 万文字の正しいデータを DeserializeSafe で読める"); }
        Console.WriteLine(s_bad == 0 ? "すべて合格" : $"★失敗 {s_bad}");
    }
    static ContextModel<List<Sale>> With(this ListContext<Sale, SaleContext> m, byte[] p) { m.LoadPrior(p); return m; }
    static void LoadPriorOnly(this ListContext<Sale, SaleContext> m, byte[] p) => m.LoadPrior(p);
}
