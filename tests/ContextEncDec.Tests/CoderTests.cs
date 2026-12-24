using ContextEncDec.Probe;

namespace ContextEncDec.Tests;

/// <summary>符号化器と復号器(仕様書 6 章)。</summary>
public class CoderTests
{
    private static byte[] Encode(IEnumerable<(uint Value, uint N)> steps)
    {
        var e = new RangeEncoder<ArraySink>(new ArraySink(new byte[1 << 16]));
        foreach (var (v, n) in steps) e.Uniform(v, n);
        e.Finish();
        var buffer = new byte[e.Sink.Length];
        var again = new RangeEncoder<ArraySink>(new ArraySink(buffer));
        foreach (var (v, n) in steps) again.Uniform(v, n);
        again.Finish();
        return buffer;
    }

    /// <summary>手本と同じになること、後ろに何が続いても読めて、使った長さが合うことを確かめる。</summary>
    private static void CheckSteps(List<(uint Value, uint N)> steps, SimpleCoder simple)
    {
        byte[] bytes = Encode(steps);
        Assert.Equal(simple.Finish(), bytes);
        foreach (byte[] after in new byte[][] { [], [0], [255], [0, 0, 0, 0, 0, 0, 0, 0], [255, 255, 255, 255, 255, 255, 255, 255] })
        {
            var d = new RangeDecoder([.. bytes, .. after]);
            foreach (var (v, n) in steps) Assert.Equal(v, d.Uniform(0, n));
            Assert.Equal(bytes.Length, d.Finish());
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(100)]
    [InlineData(3000)]
    public void 桁上がりの連なり(int length)
    {
        // 区間が 2^64 の境をまたぐ値を選び続けると、0xFFFFFFFF の語が並んで待つ。最後に、境の下と上のそれぞれで閉じる。
        foreach (int side in new[] { 0, 1 })
        {
            var steps = new List<(uint, uint)>();
            var simple = new SimpleCoder();
            void Step(uint v) { steps.Add((v, 65536)); simple.Uniform(v, 65536); }
            Step(1); Step(5);
            for (int i = 0; i < length * 2; i++)
            {
                ulong toEnd = 0 - simple.Low, r = simple.Range / 65536;
                Assert.True(toEnd < simple.Range);
                Step((uint)(toEnd / r));
            }
            ulong last = simple.Range / 65536;
            uint below = (uint)((0 - simple.Low) / last);
            Step((uint)(below + side));
            if (side == 1) Assert.InRange(simple.LongestCarry, length - 1, length + 1);
            else Assert.True(simple.LongestCarry <= 1);
            CheckSteps(steps, simple);
        }
    }

    [Fact]
    public void 和がちょうど2の64乗になる桁上がり()
    {
        var dice = new Samples.Dice(1);
        int found = 0;
        for (int turn = 0; turn < 2000; turn++)
        {
            var steps = new List<(uint, uint)>();
            var simple = new SimpleCoder();
            void Step(uint v, uint n) { steps.Add((v, n)); simple.Uniform(v, n); }
            for (int i = 0; i < 3; i++) Step((uint)dice.Next(65536), 65536);
            // 幅をちょうど 2^20 にし、2^32 の倍数の境まで 2^20 未満(16 の倍数)の所へ寄せる。
            uint n = (uint)(simple.Range >> 20);
            Assert.Equal(1UL << 20, simple.Range / n);
            ulong toEnd = (1UL << 32) - (uint)simple.Low, gap = toEnd % (1 << 20);
            if (gap == 0 || gap % 16 != 0 || toEnd >> 20 >= n) continue;
            Step((uint)(toEnd >> 20), n);
            Step((uint)(gap / 16), 65536);                // 2^64 の境に、ちょうど一致する
            Assert.Equal(1, simple.ExactCarries);
            Assert.Equal(0UL, (uint)(simple.Low >> 32));
            CheckSteps(steps, Copy(steps));               // この直後に閉じる
            for (int i = dice.Next(6); i > 0; i--) Step((uint)dice.Next(1000), 1000);
            CheckSteps(steps, simple);
            found++;
        }
        Assert.InRange(found, 50, 2000);

        static SimpleCoder Copy(List<(uint V, uint N)> steps) { var s = new SimpleCoder(); foreach (var (v, n) in steps) s.Uniform(v, n); return s; }
    }

    [Fact]
    public void すべての終わり方()
    {
        var seen = new HashSet<int>();
        var carried = 0;
        for (int bits = 0; bits <= 48; bits++)
            foreach (uint fill in new uint[] { 0, 1, 0x5555, 0xFFFF })
            {
                var steps = new List<(uint, uint)>();
                var simple = new SimpleCoder();
                int words = 0;
                for (int left = bits; left > 0; left -= 16)
                {
                    uint n = 1u << Math.Min(left, 16), v = fill & n - 1;
                    ulong before = simple.Range;
                    steps.Add((v, n));
                    simple.Uniform(v, n);
                    if (simple.Range > before || before / n < 1UL << 32) words++;
                }
                if (0 - simple.Low < simple.Range) carried++;
                CheckSteps(steps, simple);
                seen.Add(Encode(steps).Length - words * 4);
            }
        Assert.Equal([1, 2, 3, 4, 5], seen.Order());
        Assert.True(carried > 0);
    }

    [Fact]
    public void Countedは手本と同じ区間になり回数を減らしながら読める()
    {
        var dice = new Samples.Dice(5);
        foreach (int kinds in new[] { 1, 2, 3, 7, 8, 9, 200, 1000 })
        {
            var counts = Enumerable.Range(0, kinds).Select(_ => dice.Next(5)).ToArray();
            counts[^1]++;
            var values = counts.SelectMany((n, i) => Enumerable.Repeat(i, n)).OrderBy(_ => dice.Next64()).ToArray();
            var buffer = new byte[values.Length * 3 + 8];
            var e = new RangeEncoder<ArraySink>(new ArraySink(buffer));
            var simple = new SimpleCoder();
            var table = new CountTable();
            table.Set(counts);
            var left = counts.ToArray();
            foreach (int v in values)
            {
                ulong r = simple.Range / (ulong)left.Sum();
                simple.Narrow(r * (ulong)left.Take(v).Sum(), r * (ulong)left[v]);
                e.Counted(v, table);
                table.Decrease(v);
                left[v]--;
            }
            Assert.Equal(0, table.Total);
            e.Finish();
            Assert.Equal(simple.Finish(), buffer[..e.Sink.Length]);
            Assert.Throws<ArgumentOutOfRangeException>(() => table.Decrease(0));

            table.Set(counts);
            var d = new RangeDecoder(buffer.AsSpan(0, e.Sink.Length));
            foreach (int v in values) { Assert.Equal(v, d.Counted(0, table)); table.Decrease(v); }
            Assert.Equal(e.Sink.Length, d.Finish());
        }
    }

    [Fact]
    public void Countedの合計の上限と回数0の番号()
    {
        var table = new CountTable();
        table.Set([int.MaxValue - 1, 0, 1]);
        Assert.Equal(int.MaxValue, table.Total);
        var buffer = new byte[64];
        var e = new RangeEncoder<ArraySink>(new ArraySink(buffer));
        foreach (int v in new[] { 0, 2, 0, 2, 2 }) e.Counted(v, table);
        e.Finish();
        var d = new RangeDecoder(buffer.AsSpan(0, e.Sink.Length));
        foreach (int v in new[] { 0, 2, 0, 2, 2 }) Assert.Equal(v, d.Counted(0, table));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RangeEncoder<ArraySink>(new ArraySink(buffer)).Counted(1, table));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RangeEncoder<ArraySink>(new ArraySink(buffer)).Counted(3, table));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RangeEncoder<ArraySink>(new ArraySink(buffer)).Counted(-1, table));
        Assert.Throws<ArgumentOutOfRangeException>(() => table.Set([int.MaxValue, 1]));
        Assert.Throws<ArgumentOutOfRangeException>(() => table.Set([-1]));
        table.Set([0, 0]);
        Assert.Throws<InvalidDataException>(() => new RangeDecoder(new byte[8]).Counted(0, table));
    }

    [Fact]
    public void 範囲外の値は書かずに例外にする()
    {
        static void Refuses(Action<Holder> use) => Assert.Throws<ArgumentOutOfRangeException>(() => use(new Holder()));
        Refuses(h => h.New().Bit(2, ref h.Bit));
        Refuses(h => h.New().Bit(-1, ref h.Bit));
        Refuses(h => h.New().Symbol(16, ref h.Symbols));
        Refuses(h => h.New().Symbol(-1, ref h.Symbols));
        Refuses(h => h.New().Raw(0, 33));
        Refuses(h => h.New().Raw(0, -1));
        Refuses(h => h.New().Raw(8, 3));
        Refuses(h => h.New().Raw(1, 0));
        Refuses(h => h.New().Uniform(3, 3));
        Refuses(h => h.New().Uniform(0, 0));
        Refuses(h => h.New().Uniform(0, 1u << 31));
        Assert.Throws<InvalidDataException>(() => new RangeDecoder(new byte[8]).Uniform(0, 0));
        Assert.Throws<InvalidDataException>(() => new RangeDecoder(new byte[8]).Uniform(0, 1u << 31));
        Assert.Throws<InvalidDataException>(() => new RangeDecoder(new byte[8]).Raw(0, 33));
        Assert.Throws<ArgumentOutOfRangeException>(() => Cdf16.Uniform(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Cdf16.Uniform(17));
        // 初期化を忘れた表は、幅 0 の区間になる。黙って壊れたデータを書かない。
        Assert.Throws<InvalidOperationException>(() => { BitModel m = default; new Holder().New().Bit(0, ref m); });
    }

    private sealed class Holder
    {
        public BitModel Bit = BitModel.Uniform;
        public Cdf16 Symbols = Cdf16.Uniform();
        public RangeEncoder<ArraySink> New() => new(new ArraySink(new byte[64]));
    }

    [Fact]
    public void 同じ記号を長く続けても幅は0にならない()
    {
        foreach (int s in new[] { 0, 7, 15 })
        {
            var buffer = new byte[4096];
            var e = new RangeEncoder<ArraySink>(new ArraySink(buffer));
            var m = Cdf16.Uniform();
            var bit = BitModel.Uniform;
            for (int i = 0; i < 3000; i++) { e.Symbol(s, ref m); e.Bit(s & 1, ref bit); }
            for (int i = 0; i < 16; i++) { e.Symbol(i, ref m); e.Bit(i & 1, ref bit); }
            e.Finish();
            var d = new RangeDecoder(buffer.AsSpan(0, e.Sink.Length));
            m = Cdf16.Uniform();
            bit = BitModel.Uniform;
            for (int i = 0; i < 3000; i++) { Assert.Equal(s, d.Symbol(0, ref m)); Assert.Equal(s & 1, d.Bit(0, ref bit)); }
            for (int i = 0; i < 16; i++) { Assert.Equal(i, d.Symbol(0, ref m)); Assert.Equal(i & 1, d.Bit(0, ref bit)); }
            Assert.Equal(e.Sink.Length, d.Finish());
        }
    }

    [Fact]
    public void Uniformの損は小さい()
    {
        foreach (int n in new[] { 3, 65535, 65536, 65537, 1_800_000_000, int.MaxValue })
        {
            var dice = new Samples.Dice((ulong)n);
            byte[] bytes = Encode(Enumerable.Range(0, 5000).Select(_ => ((uint)dice.Next(n), (uint)n)).ToList());
            Assert.InRange(bytes.Length * 8 / 5000.0 - Math.Log2(n), -0.001, 0.04);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(8)]
    [InlineData(13)]
    public void 分かれた書込み先と入力でも同じ(int size)
    {
        var value = Samples.Sales(300);
        var model = new ListContext<Sale, SaleContext>();
        byte[] bytes = ContextCoder.Encode(value, model);
        var writer = new ChunkWriter(size);
        ContextCoder.Encode(ref writer, value, model);
        Assert.Equal(bytes, writer.ToArray());

        model.Reset();
        var d = new RangeDecoder(Segment.Split([.. bytes, 1, 2, 3, 4, 5, 6, 7, 8, 9], size));
        Assert.Equal(value, model.Code(ref d, []));
        Assert.Equal(bytes.Length, d.Finish());

        Assert.Throws<InvalidDataException>(() =>
        {
            model.Reset();
            var cut = new RangeDecoder(Segment.Split(bytes[..(bytes.Length / 2)], size));
            model.Code(ref cut, []);
        });
    }

    [Fact]
    public void 空の入力は断る()
    {
        Assert.Throws<InvalidDataException>(() => new RangeDecoder(ReadOnlySpan<byte>.Empty).Finish());
        Assert.Throws<InvalidDataException>(() => new RangeDecoder(default(System.Buffers.ReadOnlySequence<byte>)).Finish());
        Assert.Equal(1, new RangeDecoder([0]).Finish());         // 何も書かない塊は 1 バイト
    }
}
