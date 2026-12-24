using ContextEncDec.Probe;

namespace ContextEncDec.Tests;

/// <summary>0〜件数−1 の番号(仕様書 5.4 節)。</summary>
public class NumberTests
{
    public static TheoryData<NumberStyle> Styles => [.. Enum.GetValues<NumberStyle>()];

    private static IEnumerable<int> Counts()
    {
        yield return 1;
        for (int bits = 1; bits <= 30; bits++) { yield return (1 << bits) - 1; yield return 1 << bits; yield return (1 << bits) + 1; }
        yield return int.MaxValue - 1;
        yield return int.MaxValue;
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void いろいろな件数で端の番号を書ける(NumberStyle style)
    {
        var dice = new Samples.Dice(9);
        foreach (int count in Counts().Where(n => style != NumberStyle.Follow || n <= 65_536))
            foreach (int learned in new[] { 1, 12, 16 })
            {
                int[] values = [0, count - 1, count - 1, 0, count / 2, Math.Min(count / 2 + 1, count - 1), 0, 0, dice.Next(count), dice.Next(count), count - 1];
                if (style == NumberStyle.Ascending) Array.Sort(values);
                Check.RoundTrip((Count: count, Values: values), new NumbersContext(style, learned), (a, b) => a.Count == b.Count && a.Values.SequenceEqual(b.Values));
            }
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void 件数0と範囲外は例外になる(NumberStyle style)
    {
        foreach (var (count, value) in new[] { (0, 0), (-1, 0), (1, 1), (5, 5), (5, -1), (int.MaxValue, int.MaxValue), (int.MaxValue, -1) })
        {
            Op[] ops = [new('n', 0, 0, (ulong)value, count)];
            Assert.Throws<ArgumentOutOfRangeException>(() => ContextCoder.Encode(ops, new ScriptContext([new('n', 1, Style: style)], ops)));
        }
        foreach (int count in new[] { 0, -1 })
        {
            Op[] ops = [new('n', 0, 0, 0, count)];
            Assert.Throws<InvalidDataException>(() => ContextCoder.Decode(new byte[8], new ScriptContext([new('n', 1, Style: style)], ops)));
        }
    }

    [Fact]
    public void 件数が1なら何も書かない()
    {
        foreach (var style in Enum.GetValues<NumberStyle>())
        {
            Op[] ops = [.. Enumerable.Repeat(new Op('n', 0, 0, 0, 1), 1000)];
            Assert.Single(ContextCoder.Encode(ops, new ScriptContext([new('n', 1, Style: style)], ops)));
        }
    }

    [Fact]
    public void 件数が途中で変わってもよい()
    {
        // Runs: 件数が 1 になると直前の番号は 0 になり、次の 1 は「前 + 1」になる。
        Op[] ops = [.. new[] { (3, 10), (4, 10), (0, 1), (1, 10), (9, 10), (0, 2), (1, 2), (2, 3) }.Select(x => new Op('n', 0, 0, (ulong)x.Item1, x.Item2))];
        Check.RoundTrip(ops, new ScriptContext([new('n', 1)], ops), (a, b) => a.SequenceEqual(b));
        Op[] rising = [.. new[] { (3, 10), (4, 5), (0, 1), (0, 3), (2, 3) }.Select(x => new Op('n', 0, 0, (ulong)x.Item1, x.Item2))];
        Check.RoundTrip(rising, new ScriptContext([new('n', 1, Style: NumberStyle.Ascending)], rising), (a, b) => a.SequenceEqual(b));
    }

    [Fact]
    public void 小さくなる番号はAscendingで書けない()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => ContextCoder.Encode((10, [1, 5, 4]), new NumbersContext(NumberStyle.Ascending)));
        Assert.Contains("小さい順", error.Message);
    }

    [Fact]
    public void 決まりに反する番号は読むときに例外になる()
    {
        // Runs の「それ以外」で、前と同じ番号と、前 + 1 の番号を書いたもの。
        foreach (int second in new[] { 4, 5 })
        {
            byte[] bytes = ContextCoder.Encode([4, second], new ForgedRuns());
            Assert.Throws<InvalidDataException>(() => ContextCoder.Decode(bytes, new RunsPair()));
        }
        Assert.Equal([4, 7], ContextCoder.Decode(ContextCoder.Encode([4, 7], new ForgedRuns()), new RunsPair()));

        // 「前と同じ」が最初に来たもの(−1)、「前 + 1」が件数に届いたもの、差が大きすぎるもの、直前の番号より件数が減ったもの。
        Assert.Throws<InvalidDataException>(() => Read(NumberStyle.Runs, [10], c => c.Symbol(0, 3)));
        Assert.Throws<InvalidDataException>(() => Read(NumberStyle.Runs, [1, 2, 1, 2, 2], c => { c.Symbol(1, 3, 0); c.Symbol(1, 3, 1); c.Symbol(1, 3, 1); }));
        Assert.Throws<InvalidDataException>(() => Read(NumberStyle.Ascending, [2], c => c.Symbol(2, 16)));        // けた数が 2 なら、差は 2 以上
        foreach (int fewer in new[] { 5, 3, 2 })
        {
            Op[] written = [new('n', 0, 0, 5, 10), new('n', 0, 0, 5, 10)], read = [written[0], written[1] with { Extra = fewer }];
            byte[] bytes = ContextCoder.Encode(written, new ScriptContext([new('n', 1, Style: NumberStyle.Ascending)], written));
            Assert.Throws<InvalidDataException>(() => ContextCoder.Decode(bytes, new ScriptContext([new('n', 1, Style: NumberStyle.Ascending)], read)));
        }
    }

    private static Op[] Read(NumberStyle style, int[] counts, Action<Forger> write)
    {
        var forger = new Forger();
        write(forger);
        Op[] ops = [.. counts.Select(n => new Op('n', 0, 0, 0, n))];
        // 後ろは、いちばん大きい値が続くように 0xFF を並べる。
        return ContextCoder.Decode([.. forger.Finish(), 0xFF, 0xFF, 0xFF, 0xFF], new ScriptContext([new('n', 1, Style: style)], ops));
    }

    /// <summary>部品の決まりを守らずに、記号だけを並べて書く。</summary>
    private sealed class Forger
    {
        private readonly List<(int Value, int Kinds, int Table)> _symbols = [];
        public void Symbol(int value, int kinds, int table = 0) => _symbols.Add((value, kinds, table));
        public byte[] Finish()
        {
            var buffer = new byte[256];
            var e = new RangeEncoder<ArraySink>(new ArraySink(buffer));
            var tables = new Dictionary<int, Cdf16>();
            foreach (var (value, kinds, table) in _symbols)
            {
                var m = tables.TryGetValue(table, out var known) ? known : Cdf16.Uniform(kinds);
                e.Symbol(value, ref m);
                tables[table] = m;
            }
            e.Finish();
            return buffer[..e.Sink.Length];
        }
    }

    /// <summary>Runs と同じ表を使い、いつも「それ以外」で書く。</summary>
    private sealed class ForgedRuns : ContextModel<int[]>
    {
        private readonly SymbolModel _move;
        private readonly NumberModel _digits;
        public ForgedRuns() { _move = Symbols(3, 3); _digits = Number(NumberStyle.Frequent); }
        public override int[] Code<TC>(ref TC c, int[] v)
        {
            foreach (int x in v) { _move.Code(ref c, 2, 2); _digits.Code(ref c, x, 100); }
            return v;
        }
    }

    private sealed class RunsPair : ContextModel<int[]>
    {
        private readonly NumberModel _number;
        public RunsPair() => _number = Number();
        public override int[] Code<TC>(ref TC c, int[] v) => [_number.Code(ref c, TC.IsDecoding ? 0 : v[0], 100), _number.Code(ref c, TC.IsDecoding ? 0 : v[1], 100)];
    }
}
