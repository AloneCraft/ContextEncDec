using System.Text;
using ContextEncDec.Probe;

namespace ContextEncDec.Tests;

/// <summary>前に出た並びの予想、残り回数、並べた文字列、広い範囲(仕様書 5.4、5.5、5.7 節)の、端の値と矛盾した入力。</summary>
public class PartTests
{
    private static byte[] RoundTrip(ModelSpec[] specs, params Op[] ops) => Check.RoundTrip(ops, new ScriptContext(specs, ops), (a, b) => a.SequenceEqual(b));

    private static TError Refuses<TError>(ModelSpec[] specs, params Op[] ops) where TError : Exception =>
        Assert.Throws<TError>(() => ContextCoder.Encode(ops, new ScriptContext(specs, ops)));

    private static InvalidDataException Corrupt(byte[] bytes, ModelSpec[] specs, params Op[] ops) =>
        Assert.Throws<InvalidDataException>(() => ContextCoder.Decode(bytes, new ScriptContext(specs, ops)));

    /// <summary>表を、名前で区別しながら、決まりを守らない並びを書く。</summary>
    private static byte[] Forge(Action<Forger> write)
    {
        var forger = new Forger();
        write(forger);
        return forger.Finish();
    }

    private sealed class Forger
    {
        private readonly List<Func<Writer, Writer>> _steps = [];
        private readonly Dictionary<string, Cdf16> _symbols = [];
        private readonly Dictionary<string, BitModel> _bits = [];
        private ref struct Writer { public RangeEncoder<ArraySink> E; }
        private delegate TOut Func<TIn, TOut>(TIn x) where TIn : allows ref struct where TOut : allows ref struct;

        public Forger Symbol(string table, int value, int kinds = 16)
        {
            _steps.Add(w => { var m = _symbols.GetValueOrDefault(table, Cdf16.Uniform(kinds)); w.E.Symbol(value, ref m); _symbols[table] = m; return w; });
            return this;
        }
        public Forger Bit(string table, int value)
        {
            _steps.Add(w => { var m = _bits.GetValueOrDefault(table, BitModel.Uniform); w.E.Bit(value, ref m); _bits[table] = m; return w; });
            return this;
        }
        public Forger Uniform(uint value, uint n) { _steps.Add(w => { w.E.Uniform(value, n); return w; }); return this; }
        public Forger Raw(uint value, int bits) { _steps.Add(w => { w.E.Raw(value, bits); return w; }); return this; }
        /// <summary>整数。小さい数だけを、仕様書 5.1 節の形で書く。</summary>
        public Forger Small(string name, int value)
        {
            int digits = value == 0 ? 0 : (int)Math.Log2(value) + 1;
            Symbol(name + "けた", digits);
            return digits < 2 ? this : Symbol(name + "上位" + digits, value - (1 << digits - 1), 1 << digits - 1);
        }
        public byte[] Finish()
        {
            var buffer = new byte[4096];
            var w = new Writer { E = new RangeEncoder<ArraySink>(new ArraySink(buffer)) };
            foreach (var step in _steps) w = step(w);
            w.E.Finish();
            return buffer[..w.E.Sink.Length];
        }
    }

    // ---- Follow ----

    private static readonly ModelSpec[] s_follow = [new('n', 1, Style: NumberStyle.Follow)];
    private static Op Number(int value, int count) => new('n', 0, 0, (ulong)value, count);

    [Fact]
    public void Followは繰り返す並びを予想する()
    {
        var dice = new Samples.Dice(3);
        int[] cycle = [.. Enumerable.Range(0, 50).Select(_ => dice.Next(60_000))];
        Op[] ops = [.. Enumerable.Range(0, 5000).Select(i => Number(cycle[i % 50], 60_000))];
        // 1 周目に 50 件 × 約 17 ビット。その後はほとんど費用がかからない。
        Assert.InRange(RoundTrip(s_follow, ops).Length, 90, 200);
    }

    [Fact]
    public void Followの条件に合わない使い方は例外になる()
    {
        RoundTrip(s_follow, Number(65_535, 65_536), Number(0, 65_536));
        Assert.Contains("65536 まで", Refuses<ArgumentOutOfRangeException>(s_follow, Number(0, 65_537)).Message);
        Assert.Contains("65536 まで", Corrupt(new byte[8], s_follow, Number(0, 65_537)).Message);
        foreach (var (first, second) in new[] { (10, 11), (10, 9), (10, 1), (1, 10) })
        {
            Assert.Contains("途中で変えられません", Refuses<ArgumentOutOfRangeException>(s_follow, Number(0, first), Number(0, second)).Message);
            byte[] bytes = ContextCoder.Encode([Number(0, first)], new ScriptContext(s_follow, [Number(0, first)]));
            Assert.Contains("途中で変えられません", Corrupt([.. bytes, .. new byte[8]], s_follow, Number(0, first), Number(0, second)).Message);
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => new ScriptContext([new('n', 2, Style: NumberStyle.Follow)], []));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ScriptContext([new('k', 1), new('p', 2, 0, Style: NumberStyle.Follow)], []));
    }

    [Fact]
    public void Followで件数は初期化すれば変えられる()
    {
        var model = new NumbersContext(NumberStyle.Follow);
        foreach (int count in new[] { 10, 65_536, 3, 1, 500 })
        {
            (int, int[]) value = (count, [0, count - 1, 0, count - 1, count / 2, 0, count - 1]);
            byte[] bytes = ContextCoder.Encode(value, new NumbersContext(NumberStyle.Follow));
            Assert.Equal(bytes, ContextCoder.Encode(value, model));
            Assert.Equal(value.Item2, ContextCoder.Decode(bytes, model).Values);
        }
    }

    [Fact]
    public void Followの表は何度初期化しても前の値を残さない()
    {
        // 表を消さずに印で区別しているので、印が一周する所(65,535 回)を越えて確かめる。
        // 間に 1 件でも書くと同じ場所が上書きされるので、初期化だけを続け、同じ印に戻る回数の前後を 1 つずつ試す。
        (int, int[]) seen = (9, [1, 5, 3, 1, 5, 3]), probe = (9, [1, 5, 7, 1, 5, 7]);
        byte[] expected = ContextCoder.Encode(probe, new NumbersContext(NumberStyle.Follow));
        foreach (int resets in new[] { 1, 65_532, 65_533, 65_534, 65_535, 65_536 })
        {
            var model = new NumbersContext(NumberStyle.Follow);
            ContextCoder.Encode(seen, model);
            for (int i = 0; i < resets; i++) model.Reset();
            Assert.Equal(expected, ContextCoder.Encode(probe, model));
        }
    }

    [Fact]
    public void Followの外れで予想と同じ番号は例外になる()
    {
        // 件数 4 の最初の予想は 0。外れと書いてから、2 けたの番号を書く。
        static byte[] Miss(int value) => Forge(f => f.Bit("当たり0", 0).Bit("けた1", value >> 1).Bit("けた" + (2 + (value >> 1)), value & 1));
        Assert.Contains("予想と同じ", Corrupt(Miss(0), s_follow, Number(0, 4)).Message);
        for (int value = 1; value < 4; value++)
        {
            Op[] ops = [Number(value, 4)];
            Assert.Equal(ContextCoder.Encode(ops, new ScriptContext(s_follow, ops)), Miss(value));
            Assert.Equal(ops, ContextCoder.Decode(Miss(value), new ScriptContext(s_follow, ops)));
        }
    }

    // ---- 残り回数 ----

    private static readonly ModelSpec[] s_counts = [new('c', 1)];
    private static Op Begin(params int[] counts) => new('b', 0, 0, 0, counts.Length, string.Join(',', counts));
    private static Op Take(int value) => new('c', 0, 0, (ulong)value, 0);

    [Fact]
    public void 残り回数で書ける()
    {
        Assert.Single(RoundTrip(s_counts, Begin(1), Take(0)));
        RoundTrip(s_counts, [Begin(1, 1, 1, 1, 1), .. new[] { 4, 0, 2, 1, 3 }.Select(Take)]);
        RoundTrip(s_counts, [Begin(1, 3, 1), .. new[] { 1, 0, 1, 1, 2 }.Select(Take)]);
        Assert.InRange(RoundTrip(s_counts, [Begin(500), .. Enumerable.Repeat(Take(0), 500)]).Length, 1, 4);     // 種類が 1 つなら、番号には費用がかからない
        RoundTrip(s_counts, Begin(int.MaxValue), Take(0), Take(0));
        RoundTrip(s_counts, Begin(int.MaxValue - 2, 1, 1), Take(2), Take(0), Take(1));
        RoundTrip(s_counts, Begin(2, 1), Take(0), Begin(1, 1, 3), Take(2), Take(2));                             // 使い切る前に、次の表を始めてもよい
        // 合計を使い切るまでの並びは、どれも同じ出やすさになる。6! ÷ (3! 2! 1!) = 60 通り。
        Op[] ops = [Begin(3, 2, 1), .. new[] { 0, 1, 0, 2, 1, 0 }.Select(Take)];
        Op[] table = [ops[0]];
        double numbers = ContextCoder.Measure(ops, new ScriptContext(s_counts, ops)) - ContextCoder.Measure(table, new ScriptContext(s_counts, table));
        Assert.Equal(Math.Log2(60), numbers, 9);
    }

    [Fact]
    public void 残り回数の間違いは例外になる()
    {
        Refuses<ArgumentOutOfRangeException>(s_counts, Take(0));                                                 // 始める前
        Refuses<ArgumentOutOfRangeException>(s_counts, Begin(1, 2), Take(0), Take(0));                           // 残りが 0 の番号
        Refuses<ArgumentOutOfRangeException>(s_counts, Begin(1), Take(0), Take(0));                              // 使い切った後
        foreach (int value in new[] { -1, 2, int.MaxValue, int.MinValue }) Refuses<ArgumentOutOfRangeException>(s_counts, Begin(1, 2), Take(value));
        Refuses<ArgumentOutOfRangeException>(s_counts, Begin(1, 0, 2));
        Refuses<ArgumentOutOfRangeException>(s_counts, Begin(1, -1, 2));
        Refuses<ArgumentOutOfRangeException>(s_counts, Begin(int.MaxValue, 1));
        Refuses<ArgumentOutOfRangeException>(s_counts, new Op('b', 0, 0, 0, 0, "1"));
        Refuses<ArgumentException>(s_counts, new Op('b', 0, 0, 0, 3, "1,2"));

        byte[] one = ContextCoder.Encode([Begin(2, 1), Take(0)], new ScriptContext(s_counts, [Begin(2, 1), Take(0)]));
        Assert.Contains("合計が 0", Corrupt([.. one, .. new byte[8]], s_counts, Begin(2, 1), Take(0), Take(0), Take(0), Take(0)).Message);
        Assert.Contains("合計が 0", Corrupt(one, s_counts, Take(0)).Message);
        Assert.Contains("種類の数", Corrupt(one, s_counts, new Op('b', 0, 0, 0, 0)).Message);
        Assert.Contains("種類の数", Corrupt(one, s_counts, new Op('b', 0, 0, 0, -1)).Message);

        // 初期化すれば、前の表は残らない。
        var model = new MayBegin();
        ContextCoder.Encode(true, model);
        Assert.Throws<ArgumentOutOfRangeException>(() => ContextCoder.Encode(false, model));
        Assert.Throws<InvalidDataException>(() => ContextCoder.Decode(ContextCoder.Encode(true, model)[..1], model));
    }

    private sealed class MayBegin : ContextModel<bool>
    {
        private readonly CountModel _counts;
        public MayBegin() => _counts = Counts();
        public override bool Code<TC>(ref TC c, bool begin)
        {
            if (begin) _counts.Begin(ref c, [5, 6], 2);
            _counts.Code(ref c, 1);
            return begin;
        }
    }

    [Fact]
    public void 壊れた回数の表は例外になる()
    {
        // 「回数 − 1」を 2 つ。合計が 2^31−1 ちょうどなら読め、1 つ多ければ例外。
        static byte[] Counts(params ulong[] less)
        {
            Op[] ops = [new('f', 0, 0, 0, 0), .. less.Select(n => new Op('i', 1, 0, n, 0))];
            return ContextCoder.Encode(ops, new ScriptContext([new('f', 1), new('i', 1)], ops));
        }
        ContextCoder.Decode(Counts(int.MaxValue - 3, 1), new ScriptContext(s_counts, [new Op('b', 0, 0, 0, 2)]));
        foreach (ulong[] less in new ulong[][] { [int.MaxValue - 2, 1], [0, int.MaxValue], [int.MaxValue, 0], [ulong.MaxValue, 0], [1UL << 63, 1UL << 63], [1UL << 32, 0] })
            Assert.Contains("2^31−1", Corrupt(Counts(less), s_counts, new Op('b', 0, 0, 0, 2)).Message);
    }

    [Fact]
    public void 種類の数だけが大きい入力で大きな領域を確保しない()
    {
        foreach (int kinds in new[] { int.MaxValue, 1 << 28, 1 << 25 })
            foreach (byte fill in new byte[] { 0, 0xFF, 0x7F })
            {
                var model = new ScriptContext(s_counts, [new Op('b', 0, 0, 0, kinds)]);
                model.Reset();
                long before = GC.GetAllocatedBytesForCurrentThread();
                Assert.Throws<InvalidDataException>(() => { if (kinds > 1 << 25) ContextCoder.Decode(Enumerable.Repeat(fill, 12).ToArray(), model); else ContextCoder.Decode(Enumerable.Repeat(fill, 12).ToArray(), new Bounded(kinds)); });
                Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 1 << 20);
            }
    }

    private sealed class Bounded : ContextModel<int>
    {
        private readonly CountModel _counts;
        private readonly int _kinds;
        public Bounded(int kinds) { _kinds = kinds; _counts = Counts(); }
        public override ContextLimits Limits => new(1 << 20, 0);
        public override int Code<TC>(ref TC c, int v) { _counts.Begin(ref c, default, _kinds); return v; }
    }

    // ---- 並べた文字列 ----

    private static readonly ModelSpec[] s_sorted = [new('o', 1)], s_sortedRepeats = [new('o', 1, Repeats: true)];
    private static Op Sorted(string text) => new('o', 0, 0, 0, 0, text);

    [Fact]
    public void 並べた文字列を書ける()
    {
        string[][] lists =
        [
            [""], ["", ""], ["", "a", "a", "ab", "abc", "b"], ["東京", "東京都", "東北", "大阪"],
            ["あ", "い", "🍺", "🍻"],                                          // 文字の途中のバイトまで共通する
            ["b", "a", "", "z"],                                              // 順番は、部品では調べない
            [new string('x', 5000), new string('x', 5000) + "1", new string('x', 4999) + "2", "y"],
        ];
        foreach (var list in lists)
            foreach (var specs in new[] { s_sorted, s_sortedRepeats })
                RoundTrip(specs, [.. list.Select(Sorted)]);
    }

    [Fact]
    public void UTF8に直せない文字列は並べた文字列では書けない()
    {
        foreach (string bad in new[] { "\uD800", "a\uDC00b" }) Refuses<ArgumentException>(s_sorted, Sorted("a"), Sorted(bad));
        Refuses<ArgumentNullException>(s_sorted, Sorted(null!));
        // 例外の後の 1 通も正しい。
        Op[] ops = [Sorted("a"), Sorted("ab")];
        var model = new ScriptContext(s_sorted, ops);
        Assert.Throws<ArgumentException>(() => ContextCoder.Encode([Sorted("abc"), Sorted("\uD800")], model));
        Assert.Equal(ContextCoder.Encode(ops, new ScriptContext(s_sorted, ops)), ContextCoder.Encode(ops, model));
    }

    [Fact]
    public void 並べた文字列の矛盾は例外になる()
    {
        // 「a」の後に、共通する先頭が 1 バイトまでなら読め、2 バイトなら例外。
        static Forger First(Forger f) => f.Small("共通", 0).Small("残り", 1).Symbol("上0", 6).Symbol("下0,6", 1);
        Assert.Equal([Sorted("a"), Sorted("a")], ContextCoder.Decode(Forge(f => First(f).Small("共通", 1).Small("残り", 0)), new ScriptContext(s_sorted, [Sorted(""), Sorted("")])));
        Assert.Contains("前の文字列より長く", Corrupt(Forge(f => First(f).Small("共通", 2).Small("残り", 0)), s_sorted, Sorted(""), Sorted("")).Message);
        // UTF-8 として正しくない値。0x81 は、続きのバイトだけの形。
        Assert.Contains("UTF-8", Corrupt(Forge(f => f.Small("共通", 0).Small("残り", 1).Symbol("上0", 8).Symbol("下0,8", 1)), s_sorted, Sorted("")).Message);
        // 文字の途中で終わる値。全体で正しくなければ例外。
        byte[] cut = Encoding.UTF8.GetBytes("あ");
        Assert.Contains("UTF-8", Corrupt(Forge(f => f.Small("共通", 0).Small("残り", 1).Symbol("上0", cut[0] >> 4).Symbol("下0", cut[0] & 15)), s_sorted, Sorted("")).Message);
    }

    [Fact]
    public void 並べた文字列は値の全体の長さで申告する()
    {
        // 前と同じ文字列は数バイトで書けるので、全体の長さで数えないと、いくらでも長くできる。
        string text = new('x', 1000);
        Op[] ops = [.. Enumerable.Repeat(Sorted(text), 100)];
        var specs = s_sorted;
        byte[] bytes = ContextCoder.Encode(ops, new ScriptContext(specs, ops));
        foreach (var (limit, reads) in new[] { (100 * 2024L, true), (100 * 2024L - 1, false) })
        {
            var d = new RangeDecoder(bytes, new ContextLimits(limit, 0));
            var model = new ScriptContext(specs, ops);
            model.Reset();
            try { model.Code(ref d, []); Assert.True(reads); }
            catch (InvalidDataException e) { Assert.False(reads); Assert.Contains("上限", e.Message); }
        }
    }

    [Fact]
    public void 値の一覧と残り回数で列を書いて戻せる()
    {
        foreach (bool repeats in new[] { false, true })
        {
            Func<string[], string[], bool> same = (a, b) => a.SequenceEqual(b);
            foreach (string[] column in new string[][] { [], ["a"], ["a", "a", "a"], ["b", "a"], [""], ColumnContext.Sample(3000) }) Check.RoundTrip(column, new ColumnContext(repeats), same);
            // 回数で番号を書くので、並び順だけを変えても大きさはほとんど変わらない。
            var sample = ColumnContext.Sample(3000);
            Assert.InRange(ContextCoder.Encode([.. sample.Order()], new ColumnContext(repeats)).Length - ContextCoder.Encode(sample, new ColumnContext(repeats)).Length, -2, 2);
        }
    }

    // ---- 広い範囲 ----

    [Fact]
    public void 広い範囲の公平な値を書ける()
    {
        ulong[] value = WithinContext.Sample();
        Check.RoundTrip(value, new WithinContext(), (a, b) => a.SequenceEqual(b));
        Assert.Single(RoundTrip([], [.. Enumerable.Repeat(new Op('w', 0, 0, 0, 0), 1000)]));                    // 最大が 0 なら何も書かない
        var dice = new Samples.Dice(8);
        var ops = new List<Op>();
        for (int bits = 0; bits <= 64; bits++)
            foreach (int by in new[] { -1, 0, 1 })
            {
                ulong max = (bits == 64 ? 0 : 1UL << bits) + (ulong)by;
                foreach (ulong v in new ulong[] { 0, max, max / 2, max - Math.Min(max, 1), max - Math.Min(max, 70_000), max == 0 ? 0 : dice.Next64() % max }) ops.Add(new('w', 0, 0, v, 0, Max: max));
            }
        RoundTrip([], [.. ops]);
        // どの値も、ほぼ log2(最大 + 1) ビットになる。先頭が最大と違う値で、損は 2^-29 ビット程度。
        foreach (ulong max in new[] { 999UL, (1UL << 40) + 12345, ulong.MaxValue })
        {
            Op[] one = [new('w', 0, 0, max / 3, 0, Max: max)];
            Assert.Equal(Math.Log2((double)max + 1), ContextCoder.Measure(one, new ScriptContext([], one)), 6);
        }
    }

    [Fact]
    public void 最大を超える値は例外になる()
    {
        foreach (var (value, max) in new (ulong, ulong)[] { (1, 0), (6, 5), (ulong.MaxValue, ulong.MaxValue - 1), ((1UL << 40) + 1, 1UL << 40), (1UL << 63, 5) })
            Assert.Contains("超えています", Refuses<ArgumentOutOfRangeException>([], new Op('w', 0, 0, value, 0, Max: max)).Message);
        // 読んだ値は、どんな入力でも最大を超えない。
        var dice = new Samples.Dice(4);
        for (int i = 0; i < 20_000; i++)
        {
            ulong max = dice.AnySize();
            byte[] bytes = [.. BitConverter.GetBytes(dice.Chance(50) ? ulong.MaxValue : dice.Next64()), .. BitConverter.GetBytes(dice.Next64())];
            Op[] ops = [new('w', 0, 0, 0, 0, Max: max)];
            Assert.InRange(ContextCoder.Decode(bytes, new ScriptContext([], ops))[0].Value, 0UL, max);
        }
    }
}
