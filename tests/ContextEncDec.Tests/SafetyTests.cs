using System.Text;
using ContextEncDec.Probe;

namespace ContextEncDec.Tests;

/// <summary>壊れた入力と、悪意のある入力(仕様書 11 章)。</summary>
public class SafetyTests
{
    [Fact]
    public void 全位置での切断で異常終了しない()
    {
        // 切れた入力が、たまたま別の短い塊として読めることはある(仕様書 11 章)。そのときも、入力より長くは使わない。
        void Cut<T>(T value, ContextModel<T> model)
        {
            byte[] bytes = ContextCoder.Encode(value, model);
            int read = 0;
            for (int length = 0; length < bytes.Length; length++)
            {
                try
                {
                    model.Reset();
                    var d = new RangeDecoder(bytes.AsSpan(0, length), model.Limits);
                    model.Code(ref d, ContextCoder.Blank<T>());
                    Assert.InRange(d.Finish(), 1, length);
                    read++;
                }
                catch (InvalidDataException) { }
            }
            Assert.InRange(read, 0, 3);
            Assert.True(Check.ReadsOrRefuses(bytes, model));
        }
        Cut(Samples.Sales(300), new ListContext<Sale, SaleContext>());
        Cut(Samples.Everything(20), new ListContext<Everything, EverythingContext>());
        Cut(Samples.Words(150), new ListContext<string?>(new WordContext(true)));
        Cut(Node.Chain(65), new NodeContext());
        foreach (var style in Enum.GetValues<NumberStyle>()) Cut(Samples.Numbers(style, Samples.LargeCount(style), 300), new NumbersContext(style));
        foreach (bool repeats in new[] { false, true }) Cut(ColumnContext.Sample(300), new ColumnContext(repeats));
        Cut(WithinContext.Sample(), new WithinContext());
        Cut(Shop.Make(40, 1).Customers, new ListContext<Customer>(new CustomerContext()));
    }

    [Fact]
    public void 終わりを7バイトより多く越えたらその場で例外になる()
    {
        // 初めに 8 バイト、その後は 32 ビットを読むごとに 4 バイトを取り込む。越えてよいのは 7 バイトまで(仕様書 6.4 節)。
        Assert.Throws<InvalidDataException>(() => { new RangeDecoder([]); });
        for (int length = 1; length <= 40; length++)
        {
            int read = 0;
            try
            {
                var d = new RangeDecoder(new byte[length]);
                for (; read < 100; read++) d.Raw(0, 32);
            }
            catch (InvalidDataException) { }
            Assert.Equal((length + 7 - 8) / 4, read);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void 無作為な破損で異常終了や無限ループにならない(ulong seed)
    {
        var dice = new Samples.Dice(seed);
        int refused = 0, total = 0;
        void Break<T>(T value, ContextModel<T> model, int times)
        {
            byte[] bytes = ContextCoder.Encode(value, model);
            for (int i = 0; i < times; i++, total++)
            {
                byte[] broken = [.. bytes];
                switch (dice.Next(4))
                {
                    case 0: broken[dice.Next(broken.Length)] ^= (byte)(1 << dice.Next(8)); break;
                    case 1: for (int k = 1 + dice.Next(5); k > 0; k--) broken[dice.Next(broken.Length)] = (byte)dice.Next(256); break;
                    case 2: broken = [.. broken.Take(dice.Next(broken.Length)), .. Enumerable.Range(0, dice.Next(30)).Select(_ => (byte)dice.Next(256))]; break;
                    default: broken = [.. Enumerable.Range(0, dice.Next(200)).Select(_ => (byte)dice.Next(256))]; break;
                }
                if (!Check.ReadsOrRefuses(broken, model)) refused++;
            }
            Assert.Equal(bytes, ContextCoder.Encode(value, model));
        }
        Break(Samples.Sales(30, seed), new ListContext<Sale, SaleContext>(), 2000);
        Break(Samples.Everything(5, seed), new ListContext<Everything, EverythingContext>(), 1000);
        Break(Samples.Words(30, seed), new ListContext<string?>(new WordContext(false)), 1000);
        Break(Samples.Words(30, seed), new ListContext<string?>(new WordContext(true)), 1000);
        Break(Node.Chain(20), new NodeContext(), 500);
        foreach (var style in Enum.GetValues<NumberStyle>()) Break(Samples.Numbers(style, 1000, 50, seed), new NumbersContext(style), 500);
        foreach (bool repeats in new[] { false, true }) Break(ColumnContext.Sample(40, seed), new ColumnContext(repeats), 1000);
        Break(WithinContext.Sample(seed), new WithinContext(), 300);
        // 親は正しく読めていて、子だけが壊れている場合。
        var shop = Shop.Make(20, 40, seed);
        var customers = new CustomerContext();
        Break(shop.Customers, new ListContext<Customer>(customers), 1000);
        ContextCoder.Encode(shop.Customers, new ListContext<Customer>(customers));
        var places = new ShipToContext(customers.Ids);
        ContextCoder.Encode(shop.Places, new ListContext<ShipTo>(places));
        var orders = new OrderKeyContext();
        ContextCoder.Encode([.. shop.Orders.Select(o => o.Id)], new ListContext<int>(orders));
        Break(shop.Orders, new ListContext<ShopOrder>(new ShopOrderContext(customers.Ids, places.Ids, orders.Ids)), 1000);
        Break(shop.Lines, new ListContext<OrderLine>(new OrderLineContext(orders.Ids)), 1000);
        Assert.InRange(refused, total / 3, total);
    }

    /// <summary>一覧の件数だけを書き、中身を書かない。</summary>
    private sealed class OnlyCount : ContextModel<ulong>
    {
        private readonly IntModel _count;
        public OnlyCount() => _count = Integer();
        public override ulong Code<TC>(ref TC c, ulong v) => _count.Code(ref c, v);
    }

    [Fact]
    public void 書かれた件数を信用して確保しない()
    {
        var model = new ListContext<Sale, SaleContext>();
        ContextCoder.Decode(ContextCoder.Encode([], model), model);
        foreach (ulong count in new ulong[] { 5_000_000, 1UL << 40, 1UL << 63, ulong.MaxValue })
        {
            byte[] bytes = ContextCoder.Encode(count, new OnlyCount());
            long before = GC.GetAllocatedBytesForCurrentThread();
            Assert.False(Check.ReadsOrRefuses(bytes, model));
            Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 100_000);
        }
    }

    private sealed class Limited<T>(ContextModel<T> inner, ContextLimits limits) : LimitedBase<T>(inner) { public override ContextLimits Limits => limits; }

    private abstract class LimitedBase<T> : ContextModel<T>
    {
        private readonly ContextModel<T> _inner;
        protected LimitedBase(ContextModel<T> inner) => _inner = Child(inner);
        public override T Code<TC>(ref TC c, T v) => _inner.Code(ref c, v);
    }

    [Fact]
    public void 展開爆弾は上限で止まる()
    {
        // 件数 1 の番号は何も書かないので、数バイトから大きい一覧を作れる。
        byte[] zeros = ContextCoder.Encode((1, new int[1_000_000]), new NumbersContext(NumberStyle.Even));
        Assert.InRange(zeros.Length, 1, 10);
        ContextModel<(int, int[])> At(long limit) => new Limited<(int, int[])>(new NumbersContext(NumberStyle.Even), new(limit, 0));
        Assert.Equal(1_000_000, ContextCoder.Decode(zeros, At(4_000_000)).Item2.Length);
        Assert.Throws<InvalidDataException>(() => ContextCoder.Decode(zeros, At(3_999_999)));

        // 同じ文字が続く長い文字列。2 × バイト数 + 24 と数える。
        byte[] text = ContextCoder.Encode(new string('a', 100_000), new WordContext(true));
        Assert.InRange(text.Length, 1, 200);
        Assert.Equal(100_000, ContextCoder.Decode(text, new Limited<string?>(new WordContext(true), new(200_024, 0)))!.Length);
        Assert.Throws<InvalidDataException>(() => ContextCoder.Decode(text, new Limited<string?>(new WordContext(true), new(200_023, 0))));

        // 合計で数える。1 つずつは小さくても止まる。
        List<string?> many = [.. Enumerable.Range(0, 1000).Select(i => new string('a', 100) + i)];
        byte[] list = ContextCoder.Encode(many, new ListContext<string?>(new WordContext(true)));
        Assert.Throws<InvalidDataException>(() => ContextCoder.Decode(list, new Limited<List<string?>>(new ListContext<string?>(new WordContext(true)), new(100_000, 0))));

        // 書くときは数えない。
        ContextCoder.Encode(many, new Limited<List<string?>>(new ListContext<string?>(new WordContext(true)), new(1, 0)));
    }

    [Fact]
    public void 申告の端の値()
    {
        static void Refuses(long limit, Action<Reader> use) => Assert.Throws<InvalidDataException>(() => use(new Reader(limit)));
        Refuses(100, r => r.Reserve((101, 1)));
        Refuses(100, r => r.Reserve((-1, 1)));
        Refuses(100, r => r.Reserve((long.MaxValue, int.MaxValue)));
        Refuses(100, r => r.Reserve((60, 1), (41, 1)));
        Refuses(100, r => r.Reserve((101, 0)));                      // 大きさ 0 も 1 件 1 と数える
        Refuses(100, r => r.ReserveBytes(101));
        Refuses(100, r => r.ReserveBytes(-1));
        Refuses(0, r => r.Reserve(((256L << 20) + 1, 1)));           // 既定は 256 MiB
        new Reader(0).Reserve((256L << 20, 1));
        new Reader(100).Reserve((60, 1), (20, 2));
        Assert.Equal((256L << 20, 64), (default(ContextLimits).MaxDecodedBytes, default(ContextLimits).MaxDepth));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ContextLimits(-1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ContextLimits(0, -1));
    }

    private sealed class Reader(long limit)
    {
        public void Reserve(params (long Count, int Size)[] items) { var d = new RangeDecoder(new byte[8], new(limit, 0)); foreach (var (n, size) in items) d.Reserve(n, size); }
        public void ReserveBytes(long bytes) => new RangeDecoder(new byte[8], new(limit, 0)).ReserveBytes(bytes);
    }

    /// <summary>入れ子を使わずに、深い木と同じバイト列を書く。</summary>
    private sealed class FlatChain : ContextModel<int>
    {
        private readonly IntModel _value, _count;
        public FlatChain() { _value = Integer(); _count = Integer(); }
        public override int Code<TC>(ref TC c, int depth)
        {
            for (int i = 1; i <= depth; i++) { _value.CodeSigned(ref c, i); _count.Code(ref c, i < depth ? 1u : 0); }
            return depth;
        }
    }

    [Fact]
    public void 深い入れ子は書くときも読むときも止まる()
    {
        byte[] at65 = ContextCoder.Encode(65, new FlatChain()), at66 = ContextCoder.Encode(66, new FlatChain());
        Assert.Equal(at65, ContextCoder.Encode(Node.Chain(65), new NodeContext()));         // 先頭と、その先 64 段
        Assert.True(Node.Same(Node.Chain(65), ContextCoder.Decode(at65, new NodeContext())));
        Assert.Throws<InvalidOperationException>(() => ContextCoder.Encode(Node.Chain(66), new NodeContext()));
        Assert.Throws<InvalidOperationException>(() => ContextCoder.Measure(Node.Chain(66), new NodeContext()));
        Assert.Throws<InvalidDataException>(() => ContextCoder.Decode(at66, new NodeContext()));
        Assert.True(Node.Same(Node.Chain(66), ContextCoder.Decode(at66, new NodeContext(65))));

        // 上限を大きく広げても、プロセスが落ちる前に例外になる。
        var deep = new NodeContext(int.MaxValue);
        Assert.Throws<InsufficientExecutionStackException>(() => ContextCoder.Encode(Node.Chain(300_000), deep));
        Assert.Throws<InsufficientExecutionStackException>(() => ContextCoder.Measure(Node.Chain(300_000), deep));
        Assert.Throws<InsufficientExecutionStackException>(() => ContextCoder.Decode(ContextCoder.Encode(300_000, new FlatChain()), deep));
        Assert.Equal(at65, ContextCoder.Encode(Node.Chain(65), deep));
    }

    /// <summary>文字列の部品と同じ並びの表を使い、決まりに反する文字列を書く。Back があれば番号で、なければ Bytes を書く。</summary>
    private sealed class ForgedText : ContextModel<(int Kind, byte[] Bytes, ulong Back, ulong? Length)[]>
    {
        private readonly SymbolModel _kind, _byte;
        private readonly IntModel _back, _length;
        public ForgedText() { _kind = Symbols(4); _back = Integer(); _length = Integer(); _byte = Symbols(256, 256); }
        public override (int Kind, byte[] Bytes, ulong Back, ulong? Length)[] Code<TC>(ref TC c, (int Kind, byte[] Bytes, ulong Back, ulong? Length)[] v)
        {
            foreach (var x in v)
            {
                _kind.Code(ref c, x.Kind);
                if (x.Kind == 0) _back.Code(ref c, x.Back);
                if (x.Kind is 0 or 3) continue;
                _length.Code(ref c, x.Length ?? (ulong)x.Bytes.Length);
                int prev = 0;
                foreach (byte b in x.Bytes) prev = _byte.Code(ref c, b, prev);
            }
            return v;
        }
    }

    private sealed class TextPair(bool allowNull) : TextPairBase(allowNull);

    private abstract class TextPairBase : ContextModel<string?[]>
    {
        private readonly TextModel _text;
        private readonly bool _allowNull;
        protected TextPairBase(bool allowNull) { _allowNull = allowNull; _text = Text(); }
        public override string?[] Code<TC>(ref TC c, string?[] v)
        {
            var read = new string?[2];
            for (int i = 0; i < 2; i++) read[i] = _allowNull ? _text.CodeOrNull(ref c, TC.IsDecoding ? null : v[i]) : _text.Code(ref c, TC.IsDecoding ? null! : v[i]!);
            return read;
        }
    }

    [Fact]
    public void 決まりに反する文字列は読むときに例外になる()
    {
        static string?[] Read(bool allowNull, params (int, byte[], ulong, ulong?)[] items) => ContextCoder.Decode(ContextCoder.Encode(items, new ForgedText()), new TextPair(allowNull));
        static (int, byte[], ulong, ulong?) New(int kind, params byte[] bytes) => (kind, bytes, 0, null);
        static (int, byte[], ulong, ulong?) Back(ulong back) => (0, [], back, null);
        var a = New(1, (byte)'a');

        // 偽物の作り方が部品と合っていることを、正しい並びで確かめる。
        Assert.Equal(ContextCoder.Encode(["日本", "日本"], new TextPair(true)), ContextCoder.Encode([New(1, Encoding.UTF8.GetBytes("日本")), Back(0)], new ForgedText()));
        Assert.True(Read(true, a, Back(0)) is ["a", "a"]);
        Assert.True(Read(true, New(3), New(2, 0x00, 0xD8)) is [null, "\uD800"]);

        foreach (var bad in new[]
        {
            a,                                                  // 登録済みの文字列を、もう一度 UTF-8 で
            New(2, (byte)'a', 0),                               // UTF-16 で
            Back(1), Back(ulong.MaxValue),                      // 番号が範囲外
            New(1, 0xFF), New(1, 0xE3, 0x81), New(1, 0xC0, 0x80), New(1, 0xED, 0xA0, 0x80),      // UTF-8 として不正
            New(2, 1, 2, 3),                                    // UTF-16 のバイト数が奇数
            (1, [1, 2, 3], 0, 1UL << 40), (1, [1, 2, 3], 0, ulong.MaxValue), (1, [1, 2, 3], 0, 200_000_000),                // 長すぎる
        })
            Assert.Throws<InvalidDataException>(() => Read(true, a, bad));
        Assert.Throws<InvalidDataException>(() => Read(false, a, New(3)));      // null にならない項目の null
    }

    [Fact]
    public void UTF8に直せる文字列がUTF16で書かれていてもそのまま読む()
    {
        // 正しい書込みでは出てこないが、例外にはしない(仕様書 5.2 節)。
        foreach (string text in new[] { "", "a", "abc", "日本語", "🍺" })
        {
            (int, byte[], ulong, ulong?) utf16 = (2, Encoding.Unicode.GetBytes(text), 0, null), utf8 = (1, Encoding.UTF8.GetBytes(text), 0, null), back = (0, [], 0, null);
            static string?[] Read(params (int, byte[], ulong, ulong?)[] items) => ContextCoder.Decode(ContextCoder.Encode(items, new ForgedText()), new TextPair(true));
            Assert.True(Read(utf16, back) is [var first, var second] && first == text && second == text);       // 読んだ後は、ふつうに登録される
            Assert.Throws<InvalidDataException>(() => Read(utf16, utf8));
            Assert.Throws<InvalidDataException>(() => Read(utf16, utf16));
            Assert.NotEqual(ContextCoder.Encode([text, text], new TextPair(true)), ContextCoder.Encode([utf16, back], new ForgedText()));
        }
    }

    /// <summary>繰返し予想つきの文字列 1 つを、部品と同じ手順で書く。選んだ予想だけは、当たっていても「外れ」と書く。</summary>
    private sealed class ForgedRepeats(Func<int, bool> lie) : ForgedRepeatsBase(lie);

    private abstract class ForgedRepeatsBase : ContextModel<string>
    {
        private readonly SymbolModel _kind, _byte;
        private readonly IntModel _length;
        private readonly FlagModel _hit;
        private readonly Func<int, bool> _lie;
        public int Hits;                         // 正しく書けば当たる予想の数
        protected ForgedRepeatsBase(Func<int, bool> lie) { _lie = lie; _kind = Symbols(4); _length = Integer(); _byte = Symbols(256, 256); _hit = Flag(32); }
        public override string Code<TC>(ref TC c, string v)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(v);
            _kind.Code(ref c, 1);
            _length.Code(ref c, (ulong)bytes.Length);
            var places = new Dictionary<uint, int>();
            int? guess = null;
            int run = 0, prev = 0;
            uint hash = 0;
            Hits = 0;
            for (int i = 0; i < bytes.Length; i++)
            {
                uint place = hash * 2654435761u >> 16;
                if (guess is null) { guess = places.TryGetValue(place, out int at) ? at : null; run = 0; }
                places[place] = i;
                bool hit = false;
                if (guess is { } g)
                {
                    hit = bytes[g] == bytes[i] && !_lie(Hits++);
                    _hit.Code(ref c, hit, Math.Min(run, 31));
                    if (hit) { guess = g + 1; run++; } else { guess = null; run = 0; }
                }
                if (!hit) _byte.Code(ref c, bytes[i], prev);
                prev = bytes[i];
                hash = hash << 8 | bytes[i];
            }
            return v;
        }
    }

    [Fact]
    public void 予想の外れの後に同じバイトが続いてもそのまま読む()
    {
        // 正しい書込みでは出てこないが、例外にはしない(仕様書 5.2 節)。
        const string text = "/usr/lib/a.dll;/usr/lib/b.dll;/usr/lib/a.dll";
        byte[] right = ContextCoder.Encode(text, new WordContext(true));

        // 偽物の作り方が部品と合っていることを、正しい並びで確かめる。
        var honest = new ForgedRepeats(_ => false);
        Assert.Equal(right, ContextCoder.Encode(text, honest));
        Assert.InRange(honest.Hits, 10, text.Length);

        var lies = Enumerable.Range(0, honest.Hits).Select(at => new ForgedRepeats(i => i == at)).Append(new ForgedRepeats(_ => true));
        foreach (var forged in lies)
        {
            byte[] bytes = ContextCoder.Encode(text, forged);
            Assert.NotEqual(right, bytes);
            Assert.Equal(text, ContextCoder.Decode(bytes, new WordContext(true)));
        }
    }

    [Fact]
    public void 使わない番号とけた数は読むときに例外になる()
    {
        static byte[] Write(params (int Symbol, int Kinds)[] symbols)
        {
            var buffer = new byte[64];
            var e = new RangeEncoder<ArraySink>(new ArraySink(buffer));
            foreach (var (s, kinds) in symbols) { var m = Cdf16.Uniform(kinds); e.Symbol(s, ref m); }
            e.Finish();
            return [.. buffer[..e.Sink.Length], 0, 0, 0, 0, 0, 0, 0, 0];
        }
        static void Refuses(ModelSpec spec, byte[] bytes) => Assert.Throws<InvalidDataException>(() => ContextCoder.Decode(bytes, new ScriptContext([spec], [new Op(spec.Kind, 0, 0, 0, 0)])));
        Refuses(new('y', 1, 3), Write((3, 3)));
        Refuses(new('y', 1, 3), Write((15, 3)));
        Refuses(new('y', 1, 20), Write((1, 2), (4, 16)));       // 16 + 4
        Refuses(new('y', 1, 20), Write((15, 2), (15, 16)));
        Refuses(new('i', 1), Write((15, 16), (15, 16), (15, 16), (15, 16), (5, 16)));      // 65 けた
        Refuses(new('i', 1), Write((15, 16), (15, 16), (15, 16), (15, 16), (15, 16)));
        Refuses(new('i', 1), Write((2, 16), (2, 2)));           // 上位は 1 ビットなのに 2
        Refuses(new('i', 1), Write((4, 16), (8, 8)));
    }
}
