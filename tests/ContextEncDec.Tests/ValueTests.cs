using ContextEncDec.Probe;

namespace ContextEncDec.Tests;

/// <summary>値ごとの書き方(仕様書 5 章)と、端の値。</summary>
public class ValueTests
{
    private static Op[] Run(ModelSpec spec, params IEnumerable<Op> ops)
    {
        Op[] list = [.. ops];
        Check.RoundTrip(list, new ScriptContext([spec], list), (a, b) => a.SequenceEqual(b));
        return list;
    }

    [Fact]
    public void 整数の端の値()
    {
        var values = new List<ulong> { 0, 1, 2, 3, ulong.MaxValue, ulong.MaxValue - 1, long.MaxValue, 1UL << 63 };
        for (int bits = 1; bits < 64; bits++) values.AddRange([(1UL << bits) - 1, 1UL << bits, (1UL << bits) + 1]);
        Run(new('i', 2), values.Select((v, i) => new Op('i', 0, i % 2, v, 0)));
        foreach (ulong v in values) Run(new('i', 1), new Op('i', 0, 0, v, 0));        // 1 つだけの塊
    }

    [Fact]
    public void 符号つき整数の端の値()
    {
        var values = new List<long> { 0, 1, -1, 2, -2, long.MaxValue, long.MinValue, long.MinValue + 1, int.MinValue, int.MaxValue };
        for (int bits = 1; bits < 63; bits++) values.AddRange([1L << bits, -(1L << bits), (1L << bits) - 1, -(1L << bits) - 1]);
        Run(new('i', 1), values.Select(v => new Op('s', 0, 0, (ulong)v, 0)));
        foreach (long v in values) Run(new('i', 1), new Op('s', 0, 0, (ulong)v, 0));
    }

    [Fact]
    public void すべての種類の数で全部の値を書ける()
    {
        for (int symbols = 1; symbols <= 256; symbols++)
            Run(new('y', 2, symbols), Enumerable.Range(0, symbols * 2).Select(i => new Op('y', 0, i % 2, (ulong)(i / 2), 0)));
    }

    [Fact]
    public void ビットをそのまま書く()
    {
        for (int bits = 0; bits <= 32; bits++)
        {
            uint max = (uint)((1UL << bits) - 1);
            Run(new('f', 1), new Op('r', 0, 0, max, bits), new Op('r', 0, 0, 0, bits), new Op('r', 0, 0, max / 3, bits), new Op('f', 0, 0, 1, 0));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void 文字列の端の値(bool repeats)
    {
        string?[] values =
        [
            null, "", "a", "a", "", null, "日本語", "日本語の長めの文字列です。日本語の長めの文字列です。", "🍺", "\uD83C", "\uDF7A", "\uDF7A\uD83C", "a\uD800", "\uD800", "\uD800",
            "\0", "\uFFFF", "\uFFFD", "é", "e\u0301", new string('長', 5000), new string('長', 5001), new string('\uD800', 3000), "A", "a",
        ];
        Run(new('t', 2, Repeats: repeats), values.Select((v, i) => new Op('t', 0, i % 2, 0, 0, v)));
        foreach (string? v in values) Run(new('t', 1, Repeats: repeats), new Op('t', 0, 0, 0, 0, v));
    }

    [Fact]
    public void 書けない値と文脈は例外になる()
    {
        void Refuses<TError>(ModelSpec spec, Op op) where TError : Exception
        {
            var model = new ScriptContext([spec], [op]);
            Assert.Throws<TError>(() => ContextCoder.Encode([op], model));
            Assert.Throws<TError>(() => ContextCoder.Measure([op], model));
        }
        foreach (int symbols in new[] { 1, 3, 16, 17, 40, 256 })
        {
            Refuses<ArgumentOutOfRangeException>(new('y', 1, symbols), new('y', 0, 0, (ulong)symbols, 0));
            Refuses<ArgumentOutOfRangeException>(new('y', 1, symbols), new('y', 0, 0, unchecked((ulong)-1), 0));
        }
        foreach (int context in new[] { -1, 2, int.MaxValue, int.MinValue })
        {
            Refuses<ArgumentOutOfRangeException>(new('y', 2, 3), new('y', 0, context, 0, 0));
            Refuses<ArgumentOutOfRangeException>(new('y', 2, 30), new('y', 0, context, 0, 0));
            Refuses<ArgumentOutOfRangeException>(new('f', 2), new('f', 0, context, 0, 0));
            Refuses<ArgumentOutOfRangeException>(new('i', 2), new('i', 0, context, 0, 0));
            Refuses<ArgumentOutOfRangeException>(new('t', 2), new('t', 0, context, 0, 0, "a"));
            foreach (var style in Enum.GetValues<NumberStyle>()) Refuses<ArgumentOutOfRangeException>(new('n', style == NumberStyle.Follow ? 1 : 2, Style: style), new('n', 0, context, 0, 1));
        }
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => ContextCoder.Encode([new Sale { Country = (Country)3 }], new ListContext<Sale, SaleContext>()));
        Assert.Contains("種類の番号 3 が範囲外です", error.Message);
        Assert.Throws<ArgumentNullException>(() => ContextCoder.Encode([new Sale { Item = null! }], new ListContext<Sale, SaleContext>()));
        Assert.Throws<ArgumentNullException>(() => ContextCoder.Encode(null!, new ListContext<Sale, SaleContext>()));
    }

    [Fact]
    public void 復号でも文脈の範囲を確かめる()
    {
        var bytes = ContextCoder.Encode([], new ScriptContext([], []));
        foreach (var (spec, op) in new (ModelSpec, Op)[] { (new('y', 1, 3), new('y', 0, 1, 0, 0)), (new('f', 1), new('f', 0, -1, 0, 0)), (new('i', 1), new('i', 0, 1, 0, 0)), (new('n', 1), new('n', 0, 1, 0, 1)) })
            Assert.Throws<InvalidDataException>(() => ContextCoder.Decode([.. bytes, 0, 0, 0, 0, 0, 0, 0], new ScriptContext([spec], [op])));
    }

    [Fact]
    public void 使い方の例と一覧()
    {
        foreach (int count in new[] { 0, 1, 2, 15, 1000, 1025, 5000 })
            Check.RoundTrip(Samples.Sales(count), new ListContext<Sale, SaleContext>(), (a, b) => a.SequenceEqual(b));
        Check.RoundTrip(Samples.Everything(200), new ListContext<Everything, EverythingContext>(), (a, b) => a.Zip(b).All(p => Everything.Same(p.First, p.Second)));
        Check.RoundTrip(Samples.Words(500), new ListContext<string?>(new WordContext(true)), (a, b) => a.SequenceEqual(b));
        var tree = new Node { Value = -1, Children = [Node.Chain(5), new Node(), new Node { Value = int.MinValue, Children = [Node.Chain(3), Node.Chain(60)] }] };
        Check.RoundTrip(tree, new NodeContext(), Node.Same);
    }

    [Fact]
    public void 文脈を足すと縮み繰返し予想も効く()
    {
        // 実データの縮み方の約束ではなく、文脈と予想がつながっていることの確認。
        var sales = Samples.Sales(2000);
        Assert.True(ContextCoder.Measure(sales, new ListContext<Sale, SaleContext>()) < sales.Count * 12);
        List<string?> paths = [.. Enumerable.Range(0, 300).Select(i => $"/usr/share/dotnet/shared/framework/{i * 7919 % 1000}/library.dll")];
        Assert.True(ContextCoder.Measure(paths, new ListContext<string?>(new WordContext(true))) < 0.7 * ContextCoder.Measure(paths, new ListContext<string?>(new WordContext(false))));
    }

    [Fact]
    public void 空の見本と大きさ()
    {
        Assert.Empty(ContextCoder.Blank<int[]>());
        Assert.Empty(ContextCoder.Blank<int[,]>());
        Assert.Equal("", ContextCoder.Blank<string>());
        Assert.Equal(0, ContextCoder.Blank<int>());
        Assert.Null(ContextCoder.Blank<int?>());
        Assert.Null(ContextCoder.Blank<IDisposable>());
        Assert.Null(ContextCoder.Blank<ContextModel>());
        Assert.Null(ContextCoder.Blank<Sale>().Item);
        Assert.Empty(ContextCoder.Blank<List<Sale>>());
        Assert.Equal(0, ContextCoder.ObjectBytes<int>());
        Assert.Equal(40, ContextCoder.ObjectBytes<Sale>());          // 見出しと型の 16 + 参照 8 + int 2 個 8 + byte 2 個(8 に切上げ)
        Assert.Equal(16 + 8 + 8, ContextCoder.ObjectBytes<Node>());
    }
}
