using System.Buffers;
using System.Text;
using ContextEncDec;
using Demo;
using MemoryPack;

/// <summary>見直しで見つかった欠陥が、改訂版で直っていることを確かめる。</summary>
public static class Checks
{
    static int s_fail;
    static void Is(bool ok, string what) { Console.WriteLine($"{(ok ? "合格" : "★失敗")} {what}"); if (!ok) s_fail++; }
    static string Fails(Action a) { try { a(); return ""; } catch (Exception e) { return $"{e.GetType().Name}: {e.Message}"; } }

    /// 4.1 節のモデルを 1 か所ずつ壊したもの
    sealed class Broken(int kind) : ContextModel<Sale>
    {
        readonly SaleParts p = new();
        sealed class SaleParts { public int Leak; }
        IntModel _id, _price; SymbolModel _country, _currency; TextModel _item = null!; Kept<int> _prevId = null!, _prevCountry = null!; KeptMap<string, int> _last = null!;
        public Broken Build() { _id = Integer(); _country = Symbols(3, 4); _currency = Symbols(3, kind == 7 ? 1 : 3); _item = Text(); _price = Integer(2); _prevId = Keep(0); _prevCountry = Keep(3); _last = KeepMap<string, int>(); return this; }
        public override Sale Code<TC>(ref TC c, Sale v)
        {
            int basis = kind == 3 ? p.Leak : _prevId.Value;
            int id = basis + (int)_id.CodeSigned(ref c, v.Id - basis);
            var country = (Demo.Country)_country.Code(ref c, (int)v.Country, _prevCountry.Value);
            var currency = (Demo.Currency)_currency.Code(ref c, (int)v.Currency, kind == 0 ? (int)v.Country : (int)country);
            string item = _item.Code(ref c, v.Item); bool known = _last.TryGet(item, out int last);
            int price = kind == 5 ? 0 : last + (int)_price.CodeSigned(ref c, v.Price - last, known ? 1 : 0);
            _prevId.Value = kind == 1 ? v.Id : id; p.Leak = id; _prevCountry.Value = (int)country; _last.Set(item, kind == 2 ? v.Price : price);
            return TC.IsDecoding ? new Sale { Id = id, Country = country, Currency = currency, Item = item, Price = kind == 4 ? 0 : price } : v;
        }
    }

    public static void Run()
    {
        var sales = Samples.MakeSales(200, 5); Func<List<Sale>, List<Sale>, bool> same = (a, b) => a.SequenceEqual(b);
        // 1. Verify が書き間違いを見つける
        string[] names = ["v を文脈に使う", "v を次の基準に覚える", "v を鍵ごとの前回値に覚える", "持ち越しの戻し忘れ", "組立てで項目を忘れる", "項目を書き忘れる", "正しいモデル", "contexts が足りない"];
        for (int k = 0; k < names.Length; k++) { int found = 0; string msg = ""; for (int s = 0; s < 100; s++) { string m = Fails(() => ContextCoder.Verify(Samples.MakeSales(200, s), new ListContext<Sale>(new Broken(k).Build()), same)); if (m != "") { found++; msg = m; } } Is(found == (k == 6 ? 0 : 100), $"Verify {names[k]}: 100 通り中 {found} 通りで検出 {msg}"); }

        // 2. 文字列
        string[] texts = ["", "a", "りんご", "東京都千代田区丸の内一丁目", "naïve café", "😀絵文字👨‍👩‍👧", "\ud800 壊れた対", "x\udfff", "\0\u0001", new string('あ', 5000), string.Concat(Enumerable.Range(0, 3000).Select(i => (char)(i * 21 + 1)))];
        foreach (bool repeats in new[] { false, true }) { var l = texts.Concat(texts).ToList(); var m = new ListContext<string>(new TextOnly(repeats).Init()); ContextCoder.Verify(l, m, (a, b) => a.SequenceEqual(b)); Is(ContextCoder.Decode(ContextCoder.Encode(l, m), m).SequenceEqual(l), $"文字列 {l.Count} 個の往復(繰返し予想 {repeats})"); }
        { var l = new List<string?> { null, "", "あ", null, "あ" }; var m = new NullableTexts(); Is(ContextCoder.Decode(ContextCoder.Encode(l, m), m).SequenceEqual(l), "null を含む文字列の往復"); Is(Fails(() => ContextCoder.Encode([null!], new ListContext<string>(new TextOnly(false).Init()))) != "", "null を書くと例外"); }

        // 3. 整数の境界
        { ulong[] u = [0, 1, 2, 3, 15, 16, 17, 31, 32, 33, 65535, 65536, uint.MaxValue, 1ul << 32, long.MaxValue, 1ul << 63, ulong.MaxValue]; long[] i = [0, -1, 1, -2, int.MinValue, int.MaxValue, long.MinValue, long.MaxValue]; var m = new Numbers(); var v = (u, i); var b = ContextCoder.Decode(ContextCoder.Encode(v, m), m); Is(b.u.SequenceEqual(u) && b.i.SequenceEqual(i), "整数の境界の往復"); }

        // 4. 例外の後も、次の 1 通は正しい。書込み器も壊れない
        {
            var bad = new Report { Title = new string('x', 1_200_000), Sales = [.. sales, new Sale { Country = (Demo.Country)9 }] }; var good = new Report { Title = "x", Sales = sales }; byte[] want = MemoryPackSerializer.Serialize(good), wantA = ApexPack.Serializer.Serialize(good); int dup = 0, wrong = 0;
            for (int r = 0; r < 50; r++)
            {
                Fails(() => ApexPack.Serializer.Serialize(bad)); Fails(() => MemoryPackSerializer.Serialize(bad));
                var seen = new HashSet<byte[]>(ReferenceEqualityComparer.Instance); var rented = new List<byte[]>();
                foreach (int size in new[] { 4096, 65536, 262144, 1 << 20, 2 << 20, 4 << 20 }) for (int k = 0; k < 6; k++) { var a = ArrayPool<byte>.Shared.Rent(size); if (!seen.Add(a)) dup++; rented.Add(a); }
                foreach (var a in rented) ArrayPool<byte>.Shared.Return(a);
                if (!MemoryPackSerializer.Serialize(good).AsSpan().SequenceEqual(want) || !ApexPack.Serializer.Serialize(good).AsSpan().SequenceEqual(wantA)) wrong++;
            }
            Is(dup == 0 && wrong == 0, $"書込み中の例外 50 回: 同じ配列の二重貸出し {dup}、次の 1 通の誤り {wrong}");
        }

        // 5. Stream
        {
            var ms = new MemoryStream(); string again, end; using (var w = new ContextStreamWriter<Sale>(ms, new SaleContext())) { w.WriteBlock(sales.Take(100).ToArray()); Fails(() => w.WriteBlock([new Sale { Id = 1, Country = (Demo.Country)9 }])); again = Fails(() => w.WriteBlock(sales.Skip(100).ToArray())); end = Fails(w.Complete); }
            Is(again != "" && end != "", $"Stream 書込み失敗の後: 続き「{again}」 終わり「{end}」");
            Is(ReadAll(ms.ToArray(), out int n) != "" && n == 100, $"Stream 終わりの印がない: {ReadAll(ms.ToArray(), out _)}(読めた件数 {n})");
            var ok = new MemoryStream(); using (var w = new ContextStreamWriter<Sale>(ok, new SaleContext())) { foreach (var b in sales.Chunk(20)) w.WriteBlock(b); w.Complete(); }
            byte[] full = ok.ToArray(); int missed = 0, tried = 0; for (int i = 0; i < full.Length; i++) for (int bit = 0; bit < 8; bit++) { var b = (byte[])full.Clone(); b[i] ^= (byte)(1 << bit); tried++; if (ReadAll(b, out _) == "") missed++; } Is(missed == 0, $"Stream 1 ビットの破損 {tried} 通り: 見逃し {missed}");
            missed = 0; for (int i = 0; i < full.Length; i++) if (ReadAll(full[..i], out _) == "") missed++; Is(missed == 0, $"Stream 途中切れ {full.Length} 通り: 見逃し {missed}");
            Is(Fails(() => new ContextStreamReader<Sale>(new MemoryStream(full), new ChangedWithoutPlan())) is { Length: > 0 } m, $"Stream 計画番号の増やし忘れ: {Fails(() => new ContextStreamReader<Sale>(new MemoryStream(full), new ChangedWithoutPlan()))}");
            var ind = new MemoryStream(); using (var w = new ContextStreamWriter<Sale>(ind, new SaleContext(), independentBlocks: true)) { foreach (var b in sales.Chunk(50)) w.WriteBlock(b); w.Complete(); } Is(ReadAll(ind.ToArray(), out n) == "" && n == 200, $"Stream 塊ごとに初期化: {ind.Length} B(続ける場合 {full.Length} B は 20 件ごと)");
            // 1 バイトずつ届く入力
            var slow = new ContextStreamReader<Sale>(new OneByte(full), new SaleContext()); var got = new List<Sale>(); while (slow.ReadBlock(got)) { } Is(got.SequenceEqual(sales), "Stream 1 バイトずつ届く入力");
        }

        // 5b. 検査値は合うが中身が合わない塊: 途中までの値を残さない
        {
            var ok = new MemoryStream(); var liar = new Liar(); using (var w = new ContextStreamWriter<Sale>(ok, liar)) { w.WriteBlock(sales.Take(50).ToArray()); liar.Lie = true; w.WriteBlock(sales.Skip(50).Take(50).ToArray()); w.Complete(); } ok.Position = 0; var r = new ContextStreamReader<Sale>(ok, new Liar()); var l = new List<Sale>(); r.ReadBlock(l); string e = Fails(() => r.ReadBlock(l)); Is(e != "" && l.Count == 50 && l.SequenceEqual(sales.Take(50)), $"Stream 塊の途中の例外「{e}」の後に残る件数 {l.Count}");
        }
        // 5c. ApexPack の安全上限と、大きい 1 通の後の保持
        {
            byte[] b = ApexPack.Serializer.Serialize(new Report { Sales = Samples.MakeSales(2000) }); var free = ApexPack.SecurityOptions.Default; var tight = free with { MaxTotalElements = 1500 }; string e = Fails(() => ApexPack.Serializer.DeserializeSafe<Report>(b, tight)); Is(e != "" && Fails(() => ApexPack.Serializer.DeserializeSafe<Report>(b, free)) == "", $"ApexPack の上限 1,500 個で 2,000 件: {e}");
            void Big() { var l = Enumerable.Range(0, 200_000).Select(i => new Sale { Id = i, Item = $"item-{i:D9}-{i * 7919L % 1000003:D9}" }).ToList(); MemoryPackSerializer.Serialize(new Report { Sales = l }); }
            MemoryPackSerializer.Serialize(new Report { Sales = sales }); long g = GC.GetTotalMemory(true); Big(); MemoryPackSerializer.Serialize(new Report { Sales = sales }); long k = GC.GetTotalMemory(true) - g; Is(k < 4 << 20, $"20 万件の 1 通の後に残る量 {k / 1024} KiB");
        }

        // 6. 再帰する型と深さ
        {
            Node Deep(int n) { var x = new Node { Value = n }; for (int i = 1; i < n; i++) x = new Node { Value = i, Children = [x] }; return x; }
            var m = new NodeContext(); var tree = new Node { Value = 1, Children = [new() { Value = 2 }, new() { Value = 3, Children = [new() { Value = 4 }] }] }; Is(Show(ContextCoder.Decode(ContextCoder.Encode(tree, m), m)) == Show(tree), "木の往復");
            Is(Fails(() => ContextCoder.Encode(Deep(60), m)) == "" && Fails(() => ContextCoder.Encode(Deep(100), m)) != "", $"深すぎる木の書込み: {Fails(() => ContextCoder.Encode(Deep(100), m))}");
            var loose = new NodeContext(new ContextLimits(0, 100_000)); byte[] deep = ContextCoder.Encode(Deep(400), loose); Is(Fails(() => ContextCoder.Decode(deep, m)) != "", $"深い入力 {deep.Length} B の読込み: {Fails(() => ContextCoder.Decode(deep, m))}");
            byte[] veryDeep = []; var t = new Thread(() => veryDeep = ContextCoder.Encode(Deep(50_000), loose), 256 << 20); t.Start(); t.Join(); Is(Fails(() => ContextCoder.Decode(veryDeep, loose)) != "", $"上限を外した深い入力 {veryDeep.Length} B: {Fails(() => ContextCoder.Decode(veryDeep, loose))}");
            Is(Fails(() => new SelfChild()) != "", $"自分と同じ型を Child に渡す: {Fails(() => new SelfChild())[..60]}"); Is(Fails(() => new SelfChild(1)) != "", $"自分自身を Child に渡す: {Fails(() => new SelfChild(1))}");
        }

        // 7. 上限と展開爆弾
        {
            var many = Enumerable.Repeat(new Order { Id = 0, Sku = "A" }, 1_000_000).ToList(); var big = new ListContext<Order, OrderContext>(); byte[] x = ContextCoder.Encode(many, big); var small = new ListContext<Order>(new Limited());
            long a = GC.GetAllocatedBytesForCurrentThread(); string why = Fails(() => ContextCoder.Decode(x, small)); a = GC.GetAllocatedBytesForCurrentThread() - a;
            Is(why != "", $"展開爆弾 {x.Length} B → 100 万件(1 件の見積り {ContextCoder.ObjectBytes<Order>() + 8} B): 上限 16 MiB で「{why}」 確保 {a} B"); Is(ContextCoder.Decode(x, big).Count == 1_000_000, "既定の上限 256 MiB では読める");
            var text = new ListContext<string>(new TextOnly(true).Init()); byte[] y = ContextCoder.Encode([new string('a', 100_000_000)], text); a = GC.GetAllocatedBytesForCurrentThread(); why = Fails(() => ContextCoder.Decode(y, new ListContext<string>(new TextOnly(true, new ContextLimits(1 << 20, 0)).Init()))); a = GC.GetAllocatedBytesForCurrentThread() - a; Is(why != "", $"1 億文字 {y.Length} B: 上限 1 MiB で「{why}」 確保 {a / 1024} KiB");
        }

        // 8. 状態の大きさと初期化
        {
            long before = GC.GetTotalMemory(true); var keep = new ListContext<Sale, SaleContext>[20]; for (int i = 0; i < 20; i++) { keep[i] = new(); ContextCoder.Encode(sales, keep[i]); } long each = (GC.GetTotalMemory(true) - before) / 20; Console.WriteLine($"売上のモデル 1 個の実メモリ {each / 1024} KiB(表だけなら {keep[0].StateBytes / 1024} KiB)"); GC.KeepAlive(keep);
            foreach (bool rep in new[] { false, true }) { var m = new ListContext<string>(new TextOnly(rep).Init()); var one = new List<string> { "abc" }; ContextCoder.Encode(one, m); double best = 1e9; for (int r = 0; r < 200; r++) { long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); for (int i = 0; i < 500; i++) ContextCoder.Encode(one, m); best = Math.Min(best, System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalNanoseconds / 500); } Console.WriteLine($"3 文字だけの 1 通(繰返し予想 {rep}): {best:F0} ns"); }
            var log = new ContextStreamWriter<string>(Stream.Null, new TextOnly(true).Init()); long g0 = GC.GetTotalMemory(true); var rnd = new Random(1); var block = new string[1000]; for (int b = 0; b < 1000; b++) { for (int i = 0; i < block.Length; i++) block[i] = $"{b:D4}-{i:D4}-{rnd.NextInt64():x16}-{rnd.NextInt64():x16}"; log.WriteBlock(block); } Console.WriteLine($"毎回違う 43 文字を 100 万件続けた後の増加 {(GC.GetTotalMemory(true) - g0) >> 20} MiB"); GC.KeepAlive(log);
        }
        // 9. 事前学習の照合
        { var m = new ListContext<Sale, SaleContext>(); byte[] prior = ContextCoder.Train(sales.Chunk(5).Select(x => x.ToList()).ToList(), m); Is(Fails(() => new ListContext<Order, OrderContext>().LoadPrior(prior)) != "" && Fails(() => new ListContext<Sale, SaleContext>().LoadPrior(prior.AsSpan(0, prior.Length / 2))) != "", "形の違う事前学習・途中で切れた事前学習は例外"); Is(m.Fingerprint != new ListContext<Sale, SaleContext>().Fingerprint, "事前学習が違えば指紋も違う"); var n = new ListContext<Sale, SaleContext>(); n.LoadPrior(prior); Is(n.Fingerprint == m.Fingerprint, "保存して読み直すと同じ指紋"); }
        Is(ContextCoder.Decode(ContextCoder.Encode(new[] { 1, 2, 300 }, new Ints()), new Ints()).SequenceEqual([1, 2, 300]), "配列を最上位にする");
        Console.WriteLine(s_fail == 0 ? "すべて合格" : $"★失敗 {s_fail} 件");
    }
    static string ReadAll(byte[] b, out int n) { var l = new List<Sale>(); string e = Fails(() => { var r = new ContextStreamReader<Sale>(new MemoryStream(b), new SaleContext()); while (r.ReadBlock(l)) { } }); n = l.Count; return e; }
    static string Show(Node n) => $"{n.Value}({string.Join(",", n.Children.Select(Show))})";

    sealed class TextOnly(bool repeats, ContextLimits limits = default) : ContextModel<string> { TextModel? _t; readonly bool _r = repeats; public override ContextLimits Limits => limits; TextModel T => _t!; public override string Code<TC>(ref TC c, string v) => T.Code(ref c, v); internal TextOnly Init() { _t = Text(1, _r); return this; } }
    sealed class NullableTexts : ContextModel<List<string?>> { readonly TextModel _t; readonly IntModel _n; public NullableTexts() { _t = Text(); _n = Integer(); } public override List<string?> Code<TC>(ref TC c, List<string?> v) { int n = (int)_n.Code(ref c, TC.IsDecoding ? 0 : (ulong)v.Count); var l = new List<string?>(); for (int i = 0; i < n; i++) l.Add(_t.CodeOrNull(ref c, TC.IsDecoding ? null : v[i])); return l; } }
    sealed class Numbers : ContextModel<(ulong[] u, long[] i)> { readonly IntModel _a, _b, _n; public Numbers() { _a = Integer(); _b = Integer(); _n = Integer(); } public override (ulong[] u, long[] i) Code<TC>(ref TC c, (ulong[] u, long[] i) v) { var u = new ulong[_n.Code(ref c, TC.IsDecoding ? 0 : (ulong)v.u.Length)]; for (int k = 0; k < u.Length; k++) u[k] = _a.Code(ref c, TC.IsDecoding ? 0 : v.u[k]); var w = new long[_n.Code(ref c, TC.IsDecoding ? 0 : (ulong)v.i.Length)]; for (int k = 0; k < w.Length; k++) w[k] = _b.CodeSigned(ref c, TC.IsDecoding ? 0 : v.i[k]); return (u, w); } }
    sealed class Ints : ContextModel<int[]> { readonly IntModel _n, _x; public Ints() { _n = Integer(); _x = Integer(); } public override int[] Code<TC>(ref TC c, int[] v) { int n = (int)_n.Code(ref c, (ulong)v.Length); c.Reserve(n, 4); var r = TC.IsDecoding ? new int[n] : v; for (int i = 0; i < n; i++) { int x = (int)_x.CodeSigned(ref c, r[i]); if (TC.IsDecoding) r[i] = x; } return r; } }
    sealed class ChangedWithoutPlan : ContextModel<Sale> { readonly IntModel _x; public ChangedWithoutPlan() => _x = Integer(9); public override Sale Code<TC>(ref TC c, Sale v) { _x.Code(ref c, 0); return v; } }
    sealed class Liar : ContextModel<Sale> { public bool Lie; readonly SaleContext _in; int _n; readonly SymbolModel _s; public Liar() { _in = Child(new SaleContext()); _s = Symbols(3); } public override Sale Code<TC>(ref TC c, Sale v) { if (Lie && ++_n > 20) { c.Raw(uint.MaxValue, 32); c.Raw(uint.MaxValue, 32); return v; } return _in.Code(ref c, v); } }
    sealed class Limited : ContextModel<Order> { readonly OrderContext _in; public Limited() => _in = Child(new OrderContext()); public override ContextLimits Limits => new(16 << 20, 0); public override Order Code<TC>(ref TC c, Order v) => _in.Code(ref c, v); }
    sealed class SelfChild : ContextModel<int> { public SelfChild() => Child(new SelfChild()); public SelfChild(int _) => Child(this); public override int Code<TC>(ref TC c, int v) => v; }
    sealed class OneByte(byte[] b) : MemoryStream(b) { public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(1, count)); }
}
public sealed class Node { public int Value; public List<Node> Children = []; }
public sealed class NodeContext : ContextModel<Node>
{
    private readonly IntModel _value, _count; private readonly ContextLimits _limits;
    public NodeContext() : this(default) { }
    public NodeContext(ContextLimits limits) { _value = Integer(); _count = Integer(); _limits = limits; }
    public override ContextLimits Limits => _limits;
    public override Node Code<TCoder>(ref TCoder c, Node v)
    {
        int value = (int)_value.CodeSigned(ref c, v.Value);
        int n = (int)_count.Code(ref c, TCoder.IsDecoding ? 0 : (ulong)v.Children.Count);
        c.Reserve(n, 8 + ContextCoder.ObjectBytes<Node>());
        var children = TCoder.IsDecoding ? [] : v.Children;
        for (int i = 0; i < n; i++)
        {
            Node child = Nested(ref c, this, TCoder.IsDecoding ? ContextCoder.Blank<Node>() : children[i]);
            if (TCoder.IsDecoding) children.Add(child);
        }
        return TCoder.IsDecoding ? new Node { Value = value, Children = children } : v;
    }
}
