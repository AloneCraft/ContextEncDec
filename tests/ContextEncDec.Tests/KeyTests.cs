using ContextEncDec.Probe;

namespace ContextEncDec.Tests;

/// <summary>番号表と参照、候補の絞り込み、表をまたぐ番号(仕様書 5.4 節)。</summary>
public class KeyTests
{
    /// <summary>親を書いてから、子を書く。1 通の中で完結する。</summary>
    private sealed class Family<TKey> : ContextModel<(TKey[] Parents, TKey?[] Children)> where TKey : class
    {
        private readonly IntModel _count;
        private readonly ReferenceModel<TKey> _child;
        private readonly TKey[] _all;
        public KeyNumbers<TKey> Ids { get; }
        /// <param name="all">キーの番号を決める一覧。親のキーそのものは、この番号で書く。</param>
        public Family(TKey[] all, NumberStyle style, int learnedBits = 12, int capacity = 1000)
        {
            _all = all; _count = Integer(); Ids = Keys<TKey>(capacity); _child = Reference(Ids, style, learnedBits: learnedBits);
        }
        public override (TKey[] Parents, TKey?[] Children) Code<TC>(ref TC c, (TKey[] Parents, TKey?[] Children) v)
        {
            int parents = (int)_count.Code(ref c, TC.IsDecoding ? 0 : (ulong)v.Parents.Length), children = (int)_count.Code(ref c, TC.IsDecoding ? 0 : (ulong)v.Children.Length);
            var keys = new TKey[parents];
            for (int i = 0; i < parents; i++) { keys[i] = _all[(int)c.Raw(TC.IsDecoding ? 0 : (uint)Array.IndexOf(_all, v.Parents[i]), 16)]; Ids.Add(ref c, keys[i]); }
            var read = new TKey?[children];
            for (int i = 0; i < children; i++) read[i] = _child.CodeOrNull(ref c, TC.IsDecoding ? null : v.Children[i]);
            return (keys, read);
        }
    }

    private static readonly string[] s_keys = [.. Enumerable.Range(0, 400).Select(i => "key" + i)];

    private static bool Same((string[] P, string?[] C) a, (string[] P, string?[] C) b) => a.P.SequenceEqual(b.P) && a.C.SequenceEqual(b.C);

    [Fact]
    public void いろいろな件数の親を番号で書ける()
    {
        var dice = new Samples.Dice(5);
        foreach (int parents in new[] { 0, 1, 2, 3, 4, 5, 255, 256, 257, 400 })
            foreach (var style in Enum.GetValues<NumberStyle>())
                foreach (int learned in new[] { 1, 12, 16 })
                {
                    var keys = s_keys[..parents];
                    int[] picks = [.. Enumerable.Range(0, parents == 0 ? 0 : 60).Select(i => i switch { 0 or 1 => 0, 2 or 3 => parents - 1, _ => dice.Next(parents) })];
                    if (style == NumberStyle.Ascending) Array.Sort(picks);
                    string?[] children = [null, .. picks.Select(i => i % 7 == 3 ? null : keys[i]), null];
                    byte[] bytes = Check.RoundTrip((keys, children), new Family<string>(s_keys, style, learned), Same);
                    Assert.NotEmpty(bytes);
                }
    }

    [Fact]
    public void 親にないキーは書くときに例外になる()
    {
        var model = new Family<string>(s_keys, NumberStyle.Runs);
        foreach (string missing in new[] { "key9", "KEY1", "key1 ", "" })
            Assert.Contains("親にないキー", Assert.Throws<ArgumentException>(() => ContextCoder.Encode((s_keys[..5], [missing]), model)).Message);
        Assert.Contains("親にないキー", Assert.Throws<ArgumentException>(() => ContextCoder.Encode(([], ["key1"]), model)).Message);
        // 例外の後の 1 通も正しい。
        Check.RoundTrip((s_keys[..5], ["key4", null, "key0"]), model, Same);
    }

    [Fact]
    public void 重なったキーと上限を超えたキーは例外になる()
    {
        Assert.Contains("2 回", Assert.Throws<ArgumentException>(() => ContextCoder.Encode((["key1", "key2", "key1"], []), new Family<string>(s_keys, NumberStyle.Runs))).Message);
        var small = new Family<string>(s_keys, NumberStyle.Runs, capacity: 3);
        byte[] three = Check.RoundTrip((s_keys[..3], ["key2"]), small, Same);
        Assert.Contains("上限", Assert.Throws<InvalidOperationException>(() => ContextCoder.Encode((s_keys[..4], []), small)).Message);
        byte[] four = ContextCoder.Encode((s_keys[..4], []), new Family<string>(s_keys, NumberStyle.Runs));
        Assert.Contains("上限", Assert.Throws<InvalidDataException>(() => ContextCoder.Decode(four, small)).Message);
        Assert.True(Same((s_keys[..3], ["key2"]), ContextCoder.Decode(three, small)));
    }

    /// <summary>親の番号表を外から受け取り、キーを 1 つ書く。Form は 0=Code、1=CodeOrNull、2=候補から。</summary>
    private sealed class One<TKey> : ContextModel<TKey> where TKey : notnull
    {
        private readonly ReferenceModel<TKey> _key;
        public KeyRange? Range;
        public One(IKeyNumbers<TKey> keys, NumberStyle style = NumberStyle.Runs, int contexts = 1) => _key = Reference(keys, style, contexts);
        public override TKey Code<TC>(ref TC c, TKey v) => Range is { } range ? _key.Code(ref c, v, range) : _key.Code(ref c, v);
    }

    /// <summary>キーを足すだけのモデル。書いた側と読んだ側の、どちらの番号表も作れる。</summary>
    private sealed class Parents<TKey> : ContextModel<TKey> where TKey : notnull
    {
        private readonly IReadOnlyList<TKey> _all;
        public KeyNumbers<TKey> Ids { get; }
        public Parents(IReadOnlyList<TKey> all, IEqualityComparer<TKey>? comparer = null) { _all = all; Ids = Keys(comparer: comparer); }
        public override TKey Code<TC>(ref TC c, TKey v)
        {
            foreach (var key in _all) Ids.Add(ref c, key);
            return v;
        }
        public KeyNumbers<TKey> Written() { ContextCoder.Encode(_all[0], this); return Ids; }
        public KeyNumbers<TKey> Read() { ContextCoder.Decode(new byte[8], this); return Ids; }
    }

    [Fact]
    public void 子だけを初期化しても番号表は残る()
    {
        var parents = new Parents<string>(s_keys);
        var written = parents.Written();
        var child = new One<string>(written);
        byte[] bytes = ContextCoder.Encode("key7", child);
        Assert.Equal(bytes, ContextCoder.Encode("key7", child));
        Assert.Equal(400, written.Count);
        Assert.Equal("key7", written[7]);
        Assert.Equal(7, written.IndexOf("key7"));
        Assert.Equal(-1, written.IndexOf("ない"));

        var reader = new One<string>(new Parents<string>(s_keys).Read());
        Assert.Equal("key7", ContextCoder.Decode(bytes, reader));
        Assert.Equal("key7", ContextCoder.Decode(bytes, reader));

        parents.Reset();                                                      // 宣言したモデルの初期化では、空になる
        Assert.Equal(0, written.Count);
        Assert.Equal(-1, written.IndexOf("key7"));
        Assert.Throws<ArgumentException>(() => ContextCoder.Encode("key7", child));
    }

    [Fact]
    public void 読込み側の件数が違えば例外になる()
    {
        byte[] bytes = ContextCoder.Encode("key7", new One<string>(new Parents<string>(s_keys).Written()));
        foreach (int count in new[] { 8, 399 })
            Assert.Contains("件数", Assert.Throws<InvalidDataException>(() => ContextCoder.Decode(bytes, new One<string>(new Parents<string>(s_keys[..count]).Read()))).Message);
        Assert.Throws<InvalidDataException>(() => ContextCoder.Decode(bytes, new One<string>(new Parents<string>([.. s_keys, "もう 1 件"]).Read())));
    }

    [Fact]
    public void 読込みで作った番号表は書込みに使えない()
    {
        var read = new Parents<string>(s_keys).Read();
        Assert.Contains("読込みで作った", Assert.Throws<InvalidOperationException>(() => ContextCoder.Encode("key7", new One<string>(read))).Message);
        Assert.Equal("key7", read[7]);
    }

    /// <summary>行ごとに、キーを足すか、番号で書くか、書く途中で親を初期化する。</summary>
    private sealed class Steps : ContextModel<string>
    {
        private readonly KeyNumbers<string> _ids;
        private readonly ReferenceModel<string> _key;
        public Action? Between;
        public Steps(KeyNumbers<string>? outside = null) { _ids = outside ?? Keys<string>(); _key = Reference(_ids); }
        public override string Code<TC>(ref TC c, string v)
        {
            for (uint i = 0, step; (step = c.Uniform(TC.IsDecoding ? 0 : i < v.Length ? (uint)"+-!".IndexOf(v[(int)i]) : 3, 4)) != 3; i++)
            {
                if (step == 0) _ids.Add(ref c, "k" + i); else if (step == 1) _key.Code(ref c, _ids[0]); else Between!();
            }
            return v;
        }
    }

    [Fact]
    public void 番号を使い始めた後の追加は例外になる()
    {
        ContextCoder.Encode("+++--", new Steps());
        Assert.Contains("足せません", Assert.Throws<InvalidOperationException>(() => ContextCoder.Encode("+-+", new Steps())).Message);

        // 同じことを、壊れた入力で起こす。
        var buffer = new byte[64];
        var e = new RangeEncoder<ArraySink>(new ArraySink(buffer));
        var parents = new Steps();
        e.Uniform(0, 4); e.Uniform(1, 4);
        var count = Cdf16.Uniform();
        e.Symbol(1, ref count);                                               // 件数 1。番号は、件数が 1 なので書かれない
        e.Uniform(0, 4);
        e.Finish();
        Assert.Contains("足せません", Assert.Throws<InvalidDataException>(() => ContextCoder.Decode(buffer, parents)).Message);
        ContextCoder.Encode("++-", parents);                                  // 初期化すれば、また足せる
    }

    [Fact]
    public void 子の途中で番号表が空になったら例外になる()
    {
        var parents = new Parents<string>(s_keys);
        var child = new Steps(parents.Written());
        child.Between = parents.Reset;
        Assert.Throws<ArgumentOutOfRangeException>(() => ContextCoder.Encode("-!-", child));                    // 表が空なので、先頭のキーも取れない
        child = new Steps(parents.Written()) { Between = () => parents.Written() };                            // 同じ件数で作り直しても気づく
        Assert.Contains("番号表が変わりました", Assert.Throws<InvalidOperationException>(() => ContextCoder.Encode("-!-", child)).Message);
    }

    [Fact]
    public void 書込みと読込みを混ぜて足すと例外になる()
    {
        var ids = new Parents<string>(s_keys);
        ids.Written();
        var e = new RangeEncoder<ArraySink>(new ArraySink(new byte[64]));
        var d = new RangeDecoder(new byte[8]);
        try { ids.Ids.Add(ref d, "x"); Assert.Fail("例外にならない"); } catch (InvalidOperationException) { }
        ids.Read();
        try { ids.Ids.Add(ref e, "x"); Assert.Fail("例外にならない"); } catch (InvalidOperationException) { }
        ids.Reset();
        try { ids.Ids.Add(ref e, null!); Assert.Fail("例外にならない"); } catch (ArgumentNullException) { }
        try { ids.Ids.Add(ref d, null!); Assert.Fail("例外にならない"); } catch (InvalidDataException) { }
    }

    [Fact]
    public void 候補の中から選べる()
    {
        (string, int)[] keys = [.. from a in new[] { "A", "B", "D" } from b in Enumerable.Range(1, a == "B" ? 1 : 5) select (a, b)];
        var parents = new Parents<(string, int)>(keys);
        var written = parents.Written();
        KeyRange Find(string a) => written.FindRange(k => string.CompareOrdinal(k.Item1, a));
        Assert.Equal(new KeyRange(0, 5), Find("A"));
        Assert.Equal(new KeyRange(5, 1), Find("B"));
        Assert.Equal(new KeyRange(6, 0), Find("C"));
        Assert.Equal(new KeyRange(6, 5), Find("D"));
        Assert.Equal(new KeyRange(0, 0), Find("0"));
        Assert.Equal(new KeyRange(11, 0), Find("E"));
        Assert.Equal(new KeyRange(0, 11), written.FindRange(_ => 0));
        Assert.Equal(new KeyRange(3, 1), written.FindRange(k => k.CompareTo(("A", 4)) switch { < 0 => int.MinValue, 0 => 0, _ => int.MaxValue }));      // 符号だけを見る。int.MinValue は、符号を反転できない
        Assert.Equal(new KeyRange(0, 0), new Parents<int>([1]).Ids.FindRange(_ => 0));

        var reader = new Parents<(string, int)>(keys).Read();
        foreach (var style in Enum.GetValues<NumberStyle>())
            foreach (var key in keys)
            {
                byte[] bytes = ContextCoder.Encode(key, new One<(string, int)>(written, style) { Range = Find(key.Item1) });
                Assert.Equal(key, ContextCoder.Decode(bytes, new One<(string, int)>(reader, style) { Range = Find(key.Item1) }));
            }
        // 候補の外、空の候補、はみ出した候補。
        void Refuses<TError>(KeyRange range, string part) where TError : Exception =>
            Assert.Contains(part, Assert.Throws<TError>(() => ContextCoder.Encode(("A", 3), new One<(string, int)>(written) { Range = range })).Message);
        Refuses<ArgumentException>(Find("D"), "候補の中にない");
        Refuses<ArgumentException>(new KeyRange(3, 5), "候補の中にない");
        Refuses<ArgumentException>(new KeyRange(0, 2), "候補の中にない");
        Refuses<ArgumentException>(Find("C"), "候補の中にない");
        foreach (var range in new[] { new KeyRange(-1, 3), new KeyRange(0, -1), new KeyRange(0, 12), new KeyRange(11, 1), new KeyRange(int.MaxValue, int.MaxValue) })
        {
            Refuses<ArgumentOutOfRangeException>(range, "はみ出して");
            byte[] any = ContextCoder.Encode(("A", 3), new One<(string, int)>(written));
            Assert.Throws<InvalidDataException>(() => ContextCoder.Decode(any, new One<(string, int)>(reader) { Range = range }));
        }
        Assert.Throws<InvalidDataException>(() => ContextCoder.Decode(ContextCoder.Encode(("A", 3), new One<(string, int)>(written)), new One<(string, int)>(reader) { Range = new KeyRange(6, 0) }));
    }

    [Fact]
    public void Followでは候補の件数が変わると例外になる()
    {
        var written = new Parents<string>(s_keys).Written();
        var model = new TwoRanges(written);
        Assert.Contains("件数を途中で変えられません", Assert.Throws<ArgumentOutOfRangeException>(() => ContextCoder.Encode("key1", model)).Message);
    }

    private sealed class TwoRanges : ContextModel<string>
    {
        private readonly ReferenceModel<string> _key;
        public TwoRanges(IKeyNumbers<string> keys) => _key = Reference(keys, NumberStyle.Follow);
        public override string Code<TC>(ref TC c, string v) { _key.Code(ref c, v, new KeyRange(0, 5)); return _key.Code(ref c, v, new KeyRange(0, 6)); }
    }

    /// <summary>利用側が作った番号表。</summary>
    private sealed class Custom(List<long> keys) : IKeyNumbers<long>
    {
        public int Count => keys.Count;
        public long this[int number] => keys[number];
        public int IndexOf(long key) { int at = keys.BinarySearch(key); return at < 0 ? -1 : at; }
    }

    [Fact]
    public void 利用側の番号表を渡せる()
    {
        List<long> keys = [long.MinValue, -5, 0, 7, long.MaxValue];
        var model = new One<long>(new Custom(keys), NumberStyle.Even);
        foreach (long key in keys) Assert.Equal(key, ContextCoder.Decode(ContextCoder.Encode(key, model), model));
        Assert.Throws<ArgumentException>(() => ContextCoder.Encode(1, model));
        // 途中で件数が変わったら例外にする。
        var pair = new Pair(new Custom(keys)) { Between = () => keys.Add(long.MaxValue) };
        Assert.Contains("番号表が変わりました", Assert.Throws<InvalidOperationException>(() => ContextCoder.Encode(7, pair)).Message);
    }

    private sealed class Pair : ContextModel<long>
    {
        private readonly ReferenceModel<long> _key;
        public required Action Between;
        public Pair(IKeyNumbers<long> keys) => _key = Reference(keys);
        public override long Code<TC>(ref TC c, long v) { _key.Code(ref c, v); Between(); return _key.Code(ref c, v); }
    }

    private sealed class Nullable : ContextModel<int?[]>
    {
        private readonly ReferenceModel<int> _key;
        public Nullable(IKeyNumbers<int> keys) => _key = Reference(keys, contexts: 2);
        public override int?[] Code<TC>(ref TC c, int?[] v)
        {
            var read = new int?[4];
            for (int i = 0; i < 4; i++) read[i] = _key.CodeOrNull(ref c, TC.IsDecoding ? null : v[i], i % 2);
            return read;
        }
    }

    [Fact]
    public void 値型のキーのnullを書ける()
    {
        var model = new Nullable(new Parents<int>([5, 0, -7]).Written());
        int?[] value = [0, null, null, -7];
        Assert.Equal(value, ContextCoder.Decode(ContextCoder.Encode(value, model), new Nullable(new Parents<int>([5, 0, -7]).Read())));
        Assert.Throws<ArgumentException>(() => ContextCoder.Encode([0, 1, 2, 3], model));

        // TKey のまま渡すと、null は書けない。null と書かれた入力は、既定値にせず例外にする。
        byte[] nothing = ContextCoder.Encode([null, null, null, null], model);
        Assert.Throws<InvalidDataException>(() => ContextCoder.Decode(nothing, new NotNull(new Parents<int>([5, 0, -7]).Read())));
        Assert.Equal(5, ContextCoder.Decode(ContextCoder.Encode(5, new NotNull(new Parents<int>([5, 0, -7]).Written())), new NotNull(new Parents<int>([5, 0, -7]).Read())));
    }

    private sealed class NotNull : ContextModel<int>
    {
        private readonly ReferenceModel<int> _key;
        public NotNull(IKeyNumbers<int> keys) => _key = Reference(keys, contexts: 2);
        public override int Code<TC>(ref TC c, int v) => _key.CodeOrNull(ref c, v);
    }

    [Fact]
    public void nullのキーは有無を書かない書き方では例外になる()
        => Assert.Throws<ArgumentNullException>(() => ContextCoder.Encode(null!, new One<string>(new Parents<string>(s_keys).Written())));

    [Fact]
    public void 比べ方を渡せる()
    {
        var ignoringCase = new Parents<string>(["A", "b"], StringComparer.OrdinalIgnoreCase).Written();
        Assert.Equal(0, ignoringCase.IndexOf("a"));
        Assert.Equal(-1, new Parents<string>(["A", "b"]).Written().IndexOf("a"));
    }

    // ---- 店のデータ ----

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(40, 300, 1)]
    [InlineData(40, 300, 7)]
    [InlineData(300, 3000, 1000)]
    public void 店のデータを表ごとの区切りに書いて戻せる(int customers, int orders, int blockSize)
    {
        var shop = Shop.Make(customers, orders, (ulong)blockSize);
        var stream = new MemoryStream();
        shop.Write(stream, blockSize);
        stream.Position = 0;
        Assert.True(shop.Same(Shop.Read(stream)));
        Assert.Equal(stream.Length, stream.Position);
    }

    [Fact]
    public void 店のデータの手書きのモデルに間違いがない()
    {
        var shop = Shop.Make(60, 200);
        var customers = new CustomerContext();
        ContextCoder.Verify(shop.Customers, new ListContext<Customer>(customers), (a, b) => a.SequenceEqual(b));
        ContextCoder.Encode(shop.Customers, new ListContext<Customer>(customers));
        // 子の検査では読戻しも行うが、番号表は書いた側のものを使う。番号からキーは、どちらの表でも引ける。
        var places = new ShipToContext(customers.Ids);
        ContextCoder.Verify(shop.Places, new ListContext<ShipTo>(places), (a, b) => a.SequenceEqual(b));
        ContextCoder.Encode(shop.Places, new ListContext<ShipTo>(places));
        var orders = new OrderKeyContext();
        ContextCoder.Encode([.. shop.Orders.Select(o => o.Id)], new ListContext<int>(orders));
        ContextCoder.Verify(shop.Orders, new ListContext<ShopOrder>(new ShopOrderContext(customers.Ids, places.Ids, orders.Ids)), (a, b) => a.SequenceEqual(b));
        ContextCoder.Verify(shop.Lines, new ListContext<OrderLine>(new OrderLineContext(orders.Ids)), (a, b) => a.SequenceEqual(b));
    }

    [Fact]
    public void 親と子の組が違えば例外になる()
    {
        var shop = Shop.Make(40, 100);
        var first = new MemoryStream();
        shop.Write(first);
        // 顧客を 1 人減らした親に、元の子を続ける。
        var customers = new CustomerContext();
        ContextCoder.Decode(ContextCoder.Encode(shop.Customers[..39], new ListContext<Customer>(new CustomerContext())), new ListContext<Customer>(customers));
        first.Position = 0;
        var reader = new ContextStreamReader<Customer>(first, new CustomerContext());
        while (reader.ReadBlock([])) { }
        var places = new ContextStreamReader<ShipTo>(first, new ShipToContext(customers.Ids));
        Assert.Contains("件数", Assert.Throws<InvalidDataException>(() => places.ReadBlock([])).Message);
    }

    [Fact]
    public void 先頭だけ読んだ親に子を続けると例外になる()
    {
        // 親の区切りを最後まで読まずに、子へ進んだ場合。
        var shop = Shop.Make(40, 100);
        var stream = new MemoryStream();
        shop.Write(stream, 10);
        stream.Position = 0;
        var all = new CustomerContext();
        var whole = new ContextStreamReader<Customer>(stream, all);
        while (whole.ReadBlock([])) { }
        long child = stream.Position;
        stream.Position = 0;
        var part = new CustomerContext();
        new ContextStreamReader<Customer>(stream, part).ReadBlock([]);
        stream.Position = child;
        var reader = new ContextStreamReader<ShipTo>(stream, new ShipToContext(part.Ids));
        Assert.Throws<InvalidDataException>(() => reader.ReadBlock([]));
    }

    // ---- 型の契約 ----

    private sealed class Tables : IContextKeys
    {
        private readonly Dictionary<Type, object> _tables = [];
        public void Add<TKey>(IKeyNumbers<TKey> table) => _tables.Add(typeof(TKey), table);
        public IKeyNumbers<TKey> Of<TKey>() where TKey : notnull => _tables.TryGetValue(typeof(TKey), out object? table) ? (IKeyNumbers<TKey>)table : throw new InvalidOperationException($"{typeof(TKey)} の親が登録されていません。");
    }

    private sealed record Visit(string Customer) : IContextEncDec<Visit>
    {
        public static ContextModel<Visit> CreateContextModel(IContextKeys parents) => new Model(parents.Of<string>());
        private sealed class Model : ContextModel<Visit>
        {
            private readonly ReferenceModel<string> _customer;
            public Model(IKeyNumbers<string> customers) => _customer = Reference(customers);
            public override Visit Code<TC>(ref TC c, Visit v) { string customer = _customer.Code(ref c, v.Customer); return TC.IsDecoding ? new Visit(customer) : v; }
        }
    }

    private static T RoundTripByContract<T>(T value, IContextKeys writing, IContextKeys reading) where T : IContextEncDec<T>
        => ContextCoder.Decode(ContextCoder.Encode(value, T.CreateContextModel(writing)), T.CreateContextModel(reading));

    [Fact]
    public void 型に結び付けた作り方でモデルを作れる()
    {
        var writing = new Tables();
        writing.Add(new Parents<string>(s_keys).Written());
        var reading = new Tables();
        reading.Add(new Parents<string>(s_keys).Read());
        Assert.Equal(new Visit("key33"), RoundTripByContract(new Visit("key33"), writing, reading));
        Assert.NotSame(Visit.CreateContextModel(writing), Visit.CreateContextModel(writing));
        Assert.Throws<InvalidOperationException>(() => Visit.CreateContextModel(new Tables()));
    }
}
