using ContextEncDec.Probe;

namespace ContextEncDec.Tests;

/// <summary>学習の状態(仕様書 7.2 節)、宣言、計画の番号。</summary>
public class StateTests
{
    [Fact]
    public void 何通目でも同じ結果になる()
    {
        var model = new ListContext<Everything, EverythingContext>();
        var small = Samples.Everything(3, 7);
        var large = Samples.Everything(400, 8);
        byte[] first = ContextCoder.Encode(small, model), big = ContextCoder.Encode(large, model);
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(first, ContextCoder.Encode(small, model));
            ContextCoder.Decode(big, model);
            Assert.Equal(first, ContextCoder.Encode(small, model));
            ContextCoder.Measure(large, model);
            Assert.Equal(big, ContextCoder.Encode(large, model));
        }
    }

    [Fact]
    public void 例外の後の1通も正しい()
    {
        var model = new ListContext<Sale, SaleContext>();
        var sales = Samples.Sales(300);
        byte[] expected = ContextCoder.Encode(sales, new ListContext<Sale, SaleContext>());
        var bad = Samples.Sales(200, 5);
        for (int at = 0; at < 200; at += 7)
        {
            var broken = bad.ToList();
            broken[at] = broken[at] with { Currency = (Currency)9 };
            Assert.Throws<ArgumentOutOfRangeException>(() => ContextCoder.Encode(broken, model));
            Assert.Equal(expected, ContextCoder.Encode(sales, model));
            Assert.Throws<InvalidDataException>(() => ContextCoder.Decode(expected.AsSpan(0, 1 + at), model));
            Assert.Equal(sales, ContextCoder.Decode(expected, model));
        }
    }

    [Fact]
    public void 複数のスレッドで同時に使える()
    {
        // モデルはスレッドごとに 1 個。静的な部分だけを共有する。
        var sales = Samples.Sales(500);
        var everything = Samples.Everything(100);
        byte[] a = ContextCoder.Encode(sales, new ListContext<Sale, SaleContext>()), b = ContextCoder.Encode(everything, new ListContext<Everything, EverythingContext>());
        Parallel.For(0, 200, new ParallelOptions { MaxDegreeOfParallelism = 4 }, () => (new ListContext<Sale, SaleContext>(), new ListContext<Everything, EverythingContext>()), (_, _, models) =>
        {
            Assert.Equal(a, ContextCoder.Encode(sales, models.Item1));
            Assert.Equal(sales, ContextCoder.Decode(a, models.Item1));
            Assert.Equal(b, ContextCoder.Encode(everything, models.Item2));
            Assert.Equal(b, ContextCoder.Encode(ContextCoder.Decode(b, models.Item2), models.Item2));
            return models;
        }, _ => { });
    }

    [Fact]
    public void Codeの中で別の塊を書いてもよい()
    {
        var model = new Outer();
        Assert.Equal("外側と内側", ContextCoder.Decode(ContextCoder.Encode("外側と内側", model), model));
    }

    private sealed class Outer : ContextModel<string>
    {
        private readonly TextModel _text;
        private readonly WordContext _other = new(false);
        public Outer() => _text = Text();
        public override string Code<TC>(ref TC c, string v)
        {
            string text = _text.Code(ref c, v);
            for (int i = 0; i < 50; i++) c.Raw(1, 32);
            ContextCoder.Encode("じゃまをする", _other);
            return text;
        }
    }

    // 段階的なコンパイルや GC の後には、実行環境が呼出し先の控えを作り直し、数キロバイトを確保することがある。
    // どちらも起きないようにした別のプロセスで、1 回ごとに、ちょうど 0 バイトであることを確かめる。
    // TieredCompilation を止めると、初めから最適化したコードで動く。TC_CallCounting を止めると、起動直後の、最適化の前のコードのまま動く。
    [Theory]
    [InlineData("DOTNET_TieredCompilation")]
    [InlineData("DOTNET_TC_CallCounting")]
    public async Task 二回目からの書込みは確保しない(string turnOff)
        => Assert.Equal(["writes 931"], await ProbeProcess.Run(turnOff, "allocations"));

    [Fact]
    public void KeepMapは上限を超えたら最後の1件だけを残す()
    {
        var map = new KeptMap<int, string>(3);
        map.Set(1, "a"); map.Set(2, "b"); map.Set(3, "c"); map.Set(1, "d");
        Assert.True(map.TryGet(2, out _));
        Assert.True(map.TryGet(1, out string? one) && one == "d");
        map.Set(4, "e");
        Assert.False(map.TryGet(1, out _) || map.TryGet(2, out _) || map.TryGet(3, out _));
        Assert.True(map.TryGet(4, out string? four) && four == "e");
    }

    [Fact]
    public void KeepMapの鍵は等しさの決まりどおりに引ける()
    {
        static void Finds<TKey>(TKey set, TKey get, TKey other) where TKey : notnull
        {
            var map = new KeptMap<TKey, int>(10);
            map.Set(set, 7);
            Assert.True(map.TryGet(get, out int v) && v == 7);
            Assert.False(map.TryGet(other, out _));
        }
        Finds(0.0, -0.0, 1.0);
        Finds(double.NaN, BitConverter.Int64BitsToDouble(0x7FF8000000000001), 0.0);
        Finds(0f, -0f, float.Epsilon);
        Finds((Half)0, -(Half)0, Half.One);
        Finds(1.0m, 1.000m, 1.01m);
        Finds(0.00m, -0m, 1m);
        Finds(decimal.MaxValue, decimal.MaxValue, decimal.MinValue);
        Finds(new DateTime(5, DateTimeKind.Utc), new DateTime(5, DateTimeKind.Local), new DateTime(6));
        Finds(TimeSpan.MinValue, TimeSpan.MinValue, TimeSpan.Zero);
        Finds(Country.US, Country.US, Country.JP);
        Finds('a', 'a', 'b');
        Finds(true, true, false);
        Finds(long.MinValue, long.MinValue, 0L);
        Finds((1, "a"), (1, "a"), (1, "b"));
        Finds("a", "a", "A");
    }

    [Fact]
    public void 鍵を選んで同じ場所へ集めることはできない()
    {
        // long の既定のハッシュでは、上と下の 32 ビットが同じ数はすべて 0 になる。
        var hash = MixedKeys<long>.ForType!;
        Assert.InRange(Enumerable.Range(0, 10_000).Select(i => hash.GetHashCode((long)i << 32 | (uint)i)).Distinct().Count(), 9_990, 10_000);
    }

    [Fact]
    public void 計画の番号は1から252まで()
    {
        foreach (byte plan in new byte[] { 0, 253, 255 })
        {
            var model = new Planned(plan);
            for (int i = 0; i < 2; i++) Assert.Throws<InvalidOperationException>(() => ContextCoder.Encode(1, model));
            Assert.Throws<InvalidOperationException>(() => ContextCoder.Decode(new byte[8], new ListContext<int>(model)));
        }
        foreach (byte plan in new byte[] { 1, 252 }) Assert.Equal(1, ContextCoder.Decode(ContextCoder.Encode(1, new Planned(plan)), new Planned(plan)));
    }

    [Fact]
    public void 一覧は要素のモデルの番号と上限と古いモデルを引き継ぐ()
    {
        var list = new ListContext<int>(new Planned(5));
        Assert.Equal(5, list.Plan);
        Assert.Equal(1234, list.Limits.MaxDecodedBytes);
        Assert.Equal(3, list.ForPlan(3)!.Plan);
        Assert.Null(list.ForPlan(9));
        Assert.Null(new ListContext<Sale, SaleContext>().ForPlan(1));
        Assert.Equal(1, new SaleContext().Plan);
        // 古いモデルで書いたものを、ForPlan が返したモデルで読む。
        List<int> value = [1, 2, 3];
        Assert.Equal(value, ContextCoder.Decode(ContextCoder.Encode(value, new ListContext<int>(new Planned(3))), list.ForPlan(3)!));
    }

    private sealed class Planned : ContextModel<int>
    {
        private readonly byte _plan;
        private readonly IntModel _value;
        public Planned(byte plan) { _plan = plan; _value = Integer(plan + 1); }
        public override byte Plan => _plan;
        public override ContextLimits Limits => new(1234, 0);
        public override ContextModel<int>? ForPlan(byte plan) => plan < _plan ? new Planned(plan) : null;
        public override int Code<TC>(ref TC c, int v) => (int)_value.CodeSigned(ref c, v);
    }

    /// <summary>コンストラクターの中で、好きな宣言を試すモデル。</summary>
    private sealed class Declares : ContextModel<int>
    {
        private Declares() { }
        public static Declares With(Action<Declares> declare) { var m = new Declares(); declare(m); return m; }
        public void DoSymbols(int symbols, int contexts) => Symbols(symbols, contexts);
        public void DoFlag(int contexts) => Flag(contexts);
        public void DoInteger(int contexts) => Integer(contexts);
        public void DoText(int contexts) => Text(contexts);
        public void DoNumber(NumberStyle style, int contexts, int learnedBits) => Number(style, contexts, learnedBits);
        public void DoKeep() => Keep(1);
        public void DoKeepMap(int capacity) => KeepMap<int, int>(capacity);
        public void DoChild(ContextModel model) => Child(model);
        public override int Code<TC>(ref TC c, int v) => v;
    }

    [Fact]
    public void 宣言の間違いは例外になる()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Declares.With(m => m.DoSymbols(0, 1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Declares.With(m => m.DoSymbols(257, 1)));
        foreach (int contexts in new[] { 0, -1 })
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => Declares.With(m => m.DoSymbols(3, contexts)));
            Assert.Throws<ArgumentOutOfRangeException>(() => Declares.With(m => m.DoFlag(contexts)));
            Assert.Throws<ArgumentOutOfRangeException>(() => Declares.With(m => m.DoInteger(contexts)));
            Assert.Throws<ArgumentOutOfRangeException>(() => Declares.With(m => m.DoText(contexts)));
            Assert.Throws<ArgumentOutOfRangeException>(() => Declares.With(m => m.DoNumber(NumberStyle.Even, contexts, 12)));
            Assert.Throws<ArgumentOutOfRangeException>(() => Declares.With(m => m.DoKeepMap(contexts)));
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => Declares.With(m => m.DoNumber(NumberStyle.Frequent, 1, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Declares.With(m => m.DoNumber(NumberStyle.Frequent, 1, 17)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Declares.With(m => m.DoNumber((NumberStyle)5, 1, 12)));
        Assert.Throws<ArgumentException>(() => Declares.With(m => m.DoChild(m)));
        Assert.Throws<ArgumentNullException>(() => Declares.With(m => m.DoChild(null!)));
        Assert.Throws<ArgumentException>(() => Declares.With(m => { var child = new SaleContext(); m.DoChild(child); m.DoChild(child); }));

        // 使い始めた後の宣言。
        var used = Declares.With(m => m.DoFlag(1));
        used.Reset();
        foreach (Action late in new Action[] { () => used.DoSymbols(3, 1), () => used.DoFlag(1), () => used.DoInteger(1), () => used.DoText(1), () => used.DoNumber(NumberStyle.Even, 1, 12), used.DoKeep, () => used.DoKeepMap(5), () => used.DoChild(new SaleContext()) })
            Assert.Throws<InvalidOperationException>(late);
    }

    private sealed class MakesItself : ContextModel<int>
    {
        public MakesItself() => Child(new MakesItself());
        public override int Code<TC>(ref TC c, int v) => v;
    }

    [Fact]
    public void 自分と同じ型を作るモデルはプロセスが落ちる前に例外になる()
        => Assert.ThrowsAny<InsufficientExecutionStackException>(() => new MakesItself());

    private sealed class ForgetsChild : ContextModel<Sale>
    {
        private readonly SaleContext _inner = new();          // Child を忘れている
        public override Sale Code<TC>(ref TC c, Sale v) => _inner.Code(ref c, v);
    }

    [Fact]
    public void Childの登録を忘れたら最初の書込みで気づく()
    {
        var error = Assert.Throws<InvalidOperationException>(() => ContextCoder.Encode(new Sale(), new ForgetsChild()));
        Assert.Contains("Child", error.Message);
    }

    [Fact]
    public void 確率表の大きさは仕様書の数と合う()
    {
        const int Integer = 65 * 32;
        Assert.Equal(3 * 5 * 32 + Integer, Size(m => m.DoInteger(3)));
        Assert.Equal(4 * 32, Size(m => m.DoSymbols(16, 4)));
        Assert.Equal(4 * (1 + 16) * 32, Size(m => m.DoSymbols(17, 4)));
        Assert.Equal(5 * 4, Size(m => m.DoFlag(5)));
        Assert.Equal((2 + 2 * 5 + 5 + 256 + 4096) * 32 + 2 * Integer, Size(m => m.DoText(2)));
        Assert.Equal(2 * 3 * 32 + 2 * 1024 * 4, Size(m => m.DoNumber(NumberStyle.Runs, 2, 10)));
        Assert.Equal(2 * 1024 * 4, Size(m => m.DoNumber(NumberStyle.Frequent, 2, 10)));
        Assert.Equal(2 * 3 * 5 * 32 + Integer, Size(m => m.DoNumber(NumberStyle.Ascending, 2, 10)));
        Assert.Equal(0, Size(m => m.DoNumber(NumberStyle.Even, 2, 10)));
        Assert.Equal(new SaleContext().StateBytes + 5 * 32 + Integer, new ListContext<Sale, SaleContext>().StateBytes);

        static int Size(Action<Declares> declare) => Declares.With(declare).StateBytes;
    }
}
