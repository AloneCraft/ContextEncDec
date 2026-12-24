using System.Buffers.Binary;
using ContextEncDec.Probe;

namespace ContextEncDec.Tests;

/// <summary>Stream の形式と、指紋(仕様書 8.3、8.4 節)。</summary>
public class StreamTests
{
    internal static byte[] Write<T>(ContextModel<T> model, IEnumerable<T[]> blocks, bool independent = false)
    {
        var stream = new MemoryStream();
        using (var writer = new ContextStreamWriter<T>(stream, model, independent))
        {
            foreach (var block in blocks) writer.WriteBlock(block);
            writer.Complete();
        }
        return stream.ToArray();
    }

    internal static List<T> Read<T>(Stream stream, ContextModel<T> model)
    {
        var all = new List<T>();
        var reader = new ContextStreamReader<T>(stream, model);
        while (reader.ReadBlock(all)) { }
        Assert.False(reader.ReadBlock(all));
        return all;
    }

    private static List<T> Read<T>(byte[] bytes, ContextModel<T> model) => Read(new MemoryStream(bytes), model);

    /// <summary>1 バイトずつしか返さず、位置も長さも持たない Stream。終わりの後を読まれたら失敗にする。</summary>
    private sealed class Trickle(byte[] bytes) : Stream
    {
        private int _at;
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            Assert.True(_at < bytes.Length, "終わりの印より後ろを読んだ");
            buffer[0] = bytes[_at++];
            return 1;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public void いろいろな区切り方で往復する()
    {
        var sales = Samples.Sales(1000);
        foreach (bool independent in new[] { false, true })
            foreach (int size in new[] { 1, 16, 256, 1000 })
            {
                byte[] bytes = Write(new SaleContext(), sales.Chunk(size), independent);
                Assert.Equal(sales, Read(bytes, new SaleContext()));
                Assert.Equal(sales, Read(new Trickle(bytes), new SaleContext()));
            }
        Assert.Equal(16 + 12, Write(new SaleContext(), []).Length);
        Assert.Empty(Read(Write(new SaleContext(), [[], []]), new SaleContext()));      // 0 件の塊は書かない
        // 借りた配列の最初の大きさ(64 KiB)を越える塊。
        var words = Samples.Words(12_000).ToArray();
        byte[] large = Write(new WordContext(false), [words, words[..5]]);
        Assert.InRange(large.Length, 70_000, int.MaxValue);
        Assert.Equal([.. words, .. words[..5]], Read(large, new WordContext(false)));
        Assert.Equal([.. words, .. words[..5]], Read(new Trickle(large), new WordContext(false)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void 仕様書から別に書いた形式と同じバイト列になる(bool independent)
    {
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var dice = new Samples.Dice(seed);
            var words = Samples.Words(50, seed);
            ModelSpec[] specs = [new('t', 2), new('i', 3), new('n', 1, Style: NumberStyle.Follow), new('y', 1, 40), new('t', 1, Repeats: true), new('f', 2)];
            Op[] shape = [new('t', 0, 1, 0, 0), new('i', 1, 2, 0, 0), new('n', 2, 0, 0, 500), new('y', 3, 0, 0, 0), new('t', 4, 0, 0, 0), new('w', 0, 0, 0, 0, Max: 1UL << 40), new('f', 5, 1, 0, 0)];
            Op[] Item() => [.. shape.Select(op => op.Kind switch
            {
                't' => op with { Text = words[dice.Next(words.Count)] },
                'i' => op with { Value = dice.AnySize() },
                _ => op with { Value = (ulong)dice.Next(op.Kind switch { 'n' => 500, 'y' => 40, 'f' => 2, _ => int.MaxValue }) },
            })];
            Op[][][] blocks = [.. Enumerable.Range(0, dice.Next(6)).Select(_ => Enumerable.Range(0, 1 + dice.Next(9)).Select(_ => Item()).ToArray())];

            ulong fingerprint = SimpleFile.Fingerprint(SimpleFile.Shape(1, specs));
            var coder = new SimpleCoder();
            var bodies = new List<(int, byte[])>();
            foreach (var block in blocks)
            {
                if (independent) coder = new SimpleCoder(); else coder.NextBlock();
                foreach (var item in block) coder.Write(specs, item);
                bodies.Add((block.Length, coder.Finish()));
            }
            byte[] expected = SimpleFile.Wrap(1, fingerprint, independent, bodies);
            Assert.Equal(expected, Write(new ScriptContext(specs, shape), blocks, independent));
            Assert.Equal(blocks.SelectMany(b => b).SelectMany(i => i), Read(expected, new ScriptContext(specs, shape)).SelectMany(i => i));
        }
    }

    private sealed class Nest : ContextModel<int>
    {
        private readonly byte _plan;
        public Nest(byte plan, ModelSpec[] specs, params ContextModel[] children)
        {
            _plan = plan;
            Tables = Child(new ScriptContext(specs, []));
            Flag(3);
            foreach (var child in children) Child(child);
        }
        public ScriptContext Tables { get; }
        public override byte Plan => _plan;
        public override int Code<TC>(ref TC c, int v) => v;
    }

    [Fact]
    public void 指紋は仕様書から計算した値と同じ()
    {
        ModelSpec[][] all =
        [
            [], [new('y', 3, 16)], [new('y', 3, 17)], [new('y', 2, 256), new('f', 7)], [new('i', 4)], [new('t', 3)], [new('t', 2, Repeats: true)],
            .. Enum.GetValues<NumberStyle>().Select(s => new ModelSpec[] { new('n', s == NumberStyle.Follow ? 1 : 2, Style: s, LearnedBits: 9) }),
            [new('c', 1)], [new('o', 1)], [new('o', 1, Repeats: true)],
            .. Enum.GetValues<NumberStyle>().Select(s => new ModelSpec[] { new('k', 1), new('p', s == NumberStyle.Follow ? 1 : 3, 0, Style: s, LearnedBits: 5) }),
        ];
        var seen = new HashSet<ulong>();
        foreach (var specs in all)
        {
            var model = new ScriptContext(specs, []);
            Assert.Equal(SimpleFile.Fingerprint(SimpleFile.Shape(1, specs)), model.Fingerprint);
            ulong before = model.Fingerprint;
            seen.Add(before);
            model.Reset();
            Assert.Equal(before, model.Fingerprint);
        }
        Assert.Equal(all.Length - 1, seen.Count);                             // 表のない Even と、宣言なしだけが同じになる
        // 子は、登録した順に、番号も含めて続ける。
        ModelSpec[] first = [new('i', 1)], second = [new('t', 1)];
        var nest = new Nest(7, first, new Nest(9, second));
        Assert.Equal(SimpleFile.Fingerprint(SimpleFile.Shape(7, new ModelSpec('f', 3)), SimpleFile.Shape(1, first), SimpleFile.Shape(9, new ModelSpec('f', 3)), SimpleFile.Shape(1, second)), nest.Fingerprint);
        Assert.NotEqual(nest.Fingerprint, new Nest(7, first, new Nest(10, second)).Fingerprint);
    }

    [Fact]
    public void 指紋を読んでも学習の状態は変わらない()
    {
        var sales = Samples.Sales(300);
        byte[] expected = Write(new SaleContext(), sales.Chunk(100));
        var model = new SaleContext();
        var stream = new MemoryStream();
        using var writer = new ContextStreamWriter<Sale>(stream, model);
        foreach (var block in sales.Chunk(100)) { writer.WriteBlock(block); _ = model.Fingerprint; }
        writer.Complete();
        Assert.Equal(expected, stream.ToArray());
    }

    [Fact]
    public void 続けて並べた区切りを読める()
    {
        var sales = Samples.Sales(100);
        var stream = new MemoryStream();
        stream.Write(Write(new SaleContext(), sales.Chunk(30)));
        long middle = stream.Position;
        stream.Write(Write(new WordContext(true), [["東京", null, "東京"]]));
        stream.WriteByte(77);
        stream.Position = 0;
        Assert.Equal(sales, Read(stream, new SaleContext()));
        Assert.Equal(middle, stream.Position);
        Assert.Equal(["東京", null, "東京"], Read(stream, new WordContext(true)));
        Assert.Equal(77, stream.ReadByte());
    }

    [Fact]
    public void 独立の塊は途中から読める()
    {
        var sales = Samples.Sales(400);
        var stream = new MemoryStream();
        var at = new List<long>();
        using (var writer = new ContextStreamWriter<Sale>(stream, new SaleContext(), independentBlocks: true))
        {
            foreach (var block in sales.Chunk(100)) { at.Add(stream.Position); writer.WriteBlock(block); }
            writer.Complete();
        }
        foreach (int i in new[] { 2, 0, 3, 1 })
        {
            stream.Position = 0;
            var reader = new ContextStreamReader<Sale>(stream, new SaleContext());
            stream.Position = at[i];
            var got = new List<Sale>();
            Assert.True(reader.ReadBlock(got));
            Assert.Equal(sales.Skip(i * 100).Take(100), got);
        }
        // 続きの塊は、途中から読めない。
        byte[] chained = Write(new SaleContext(), sales.Chunk(100));
        int first = 16 + 12 + BinaryPrimitives.ReadInt32LittleEndian(chained.AsSpan(16));
        Assert.Throws<InvalidDataException>(() => Read([.. chained[..16], .. chained[first..]], new SaleContext()));
    }

    [Fact]
    public void すべてのビットの破損とすべての途中切れで例外になる()
    {
        byte[] bytes = Write(new SaleContext(), Samples.Sales(60).Chunk(25));
        var model = new SaleContext();
        for (int bit = 0; bit < bytes.Length * 8; bit++)
        {
            byte[] broken = [.. bytes];
            broken[bit / 8] ^= (byte)(1 << bit % 8);
            Assert.Throws<InvalidDataException>(() => Read(broken, model));
        }
        for (int length = 0; length < bytes.Length; length++)
        {
            Assert.Throws<InvalidDataException>(() => Read(bytes[..length], model));
            Assert.Throws<InvalidDataException>(() => Read(new MemoryStream(bytes, 0, length), model));
        }
    }

    [Fact]
    public void 塊の抜けと入れ替わりと重複が見つかる()
    {
        byte[] bytes = Write(new SaleContext(), Samples.Sales(300).Chunk(100));
        var blocks = new List<byte[]>();
        for (int at = 16; at < bytes.Length;)
        {
            int size = 12 + BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at));
            blocks.Add(bytes[at..(at + size)]);
            at += size;
        }
        Assert.Equal(4, blocks.Count);
        foreach (int[] order in new int[][] { [0, 2, 3], [1, 2, 3], [0, 1, 3], [3], [1, 0, 2, 3], [0, 1, 1, 2, 3] })
            Assert.Throws<InvalidDataException>(() => Read([.. bytes[..16], .. order.SelectMany(i => blocks[i])], new SaleContext()));
    }

    [Fact]
    public void 終わりの印がなければ例外になる()
    {
        var stream = new MemoryStream();
        using (var writer = new ContextStreamWriter<Sale>(stream, new SaleContext())) writer.WriteBlock(Samples.Sales(10).ToArray());
        var all = new List<Sale>();
        var reader = new ContextStreamReader<Sale>(new MemoryStream(stream.ToArray()), new SaleContext());
        Assert.True(reader.ReadBlock(all));
        Assert.Throws<InvalidDataException>(() => reader.ReadBlock(all));
        Assert.Equal(10, all.Count);
        Assert.True(stream.CanWrite);                         // Dispose は Stream を閉じない
    }

    [Fact]
    public void 見出しの間違いは復号の前に例外になる()
    {
        byte[] bytes = Write(new SaleContext(), [Samples.Sales(5).ToArray()]);
        void Refuses(int at, byte value, string part)
        {
            byte[] broken = [.. bytes];
            broken[at] = value;
            Assert.Contains(part, Assert.Throws<InvalidDataException>(() => new ContextStreamReader<Sale>(new MemoryStream(broken), new SaleContext())).Message);
        }
        Refuses(0, (byte)'X', "Stream ではありません");
        Refuses(4, 2, "版");
        foreach (byte flags in new byte[] { 0, 2, 5, 0x81 }) Refuses(5, flags, "旗");
        foreach (byte plan in new byte[] { 0, 253, 255 }) Refuses(6, plan, "使えません");
        Refuses(6, 2, "読むモデルがありません");
        Refuses(7, 1, "予約");
        Refuses(8, (byte)(bytes[8] ^ 1), "計画の中身が違います");
        Assert.Throws<InvalidDataException>(() => new ContextStreamReader<string?>(new MemoryStream(bytes), new WordContext(false)));
        // 番号表を持つモデルに、塊ごとの初期化の旗。
        byte[] keys = Write(new CustomerContext(), [[new Customer { Id = "a", Name = "b" }]]);
        keys[5] = 3;
        Assert.Contains("番号表", Assert.Throws<InvalidDataException>(() => new ContextStreamReader<Customer>(new MemoryStream(keys), new CustomerContext())).Message);
    }

    [Fact]
    public void 検査値が正しくても中身の矛盾は例外になる()
    {
        var model = new WordContext(false);
        ulong fingerprint = model.Fingerprint;
        byte[] body = ContextCoder.Encode("東京", new WordContext(false));
        Assert.Equal(["東京"], Read(SimpleFile.Wrap(1, fingerprint, false, [(1, body)]), model));
        (int, byte[])[] bad = [(1, [.. body, 0]), (2, body), (0, body), (0, ContextCoder.Encode([], new ScriptContext([], []))), (1, []), (int.MaxValue, body), (-1, body)];
        foreach (var block in bad)
        {
            Assert.Throws<InvalidDataException>(() => Read(SimpleFile.Wrap(1, fingerprint, false, [block]), model));
        }
        // 長さだけが大きい入力で、その分を確保しない。64 MiB を超えたら、読む前に断る。
        foreach (int length in new[] { 64 << 20, (64 << 20) + 1, -1 })
        {
            byte[] header = SimpleFile.Wrap(1, fingerprint, false, [])[..16];
            byte[] bytes = [.. header, .. BitConverter.GetBytes(length), .. BitConverter.GetBytes(1), .. new byte[100]];
            var source = new Watched(bytes);
            var reader = new ContextStreamReader<string?>(source, model);
            Assert.Throws<InvalidDataException>(() => reader.ReadBlock([]));
            Assert.InRange(source.Largest, 1, 1 << 17);
        }
    }

    /// <summary>一度に頼まれた大きさを覚える。配列は使い回されるので、確保した量では気づけない。</summary>
    private sealed class Watched(byte[] bytes) : MemoryStream(bytes)
    {
        public int Largest;
        public override int Read(Span<byte> buffer) { Largest = Math.Max(Largest, buffer.Length); return base.Read(buffer); }
    }

    [Fact]
    public void 書込みで例外が出たら以後は使えない()
    {
        var sales = Samples.Sales(50).ToArray();
        var bad = sales.ToArray();
        bad[30] = bad[30] with { Country = (Country)9 };
        var stream = new MemoryStream();
        var writer = new ContextStreamWriter<Sale>(stream, new SaleContext());
        writer.WriteBlock(sales);
        long length = stream.Length;
        Assert.Throws<ArgumentOutOfRangeException>(() => writer.WriteBlock(bad));
        Assert.Throws<InvalidOperationException>(() => writer.WriteBlock(sales));
        Assert.Throws<InvalidOperationException>(() => writer.WriteBlock([]));
        Assert.Throws<InvalidOperationException>(writer.Complete);
        Assert.Equal(length, stream.Length);

        // Stream の側の例外でも同じ。
        var failing = new MemoryStream(new byte[100]);
        writer = new ContextStreamWriter<Sale>(failing, new SaleContext());
        Assert.Throws<NotSupportedException>(() => writer.WriteBlock(Samples.Sales(500).ToArray()));
        Assert.Throws<InvalidOperationException>(() => writer.WriteBlock(sales));

        // 終わりの後と、片付けた後。
        writer = new ContextStreamWriter<Sale>(new MemoryStream(), new SaleContext());
        writer.Complete();
        Assert.Throws<InvalidOperationException>(() => writer.WriteBlock(sales));
        Assert.Throws<InvalidOperationException>(writer.Complete);
        writer.Dispose();
        writer.Dispose();
        Assert.Throws<ObjectDisposedException>(() => writer.WriteBlock(sales));
    }

    [Fact]
    public void 読込みで例外が出たら足した分を取り除き以後は使えない()
    {
        var model = new WordContext(false);
        // 2 つ目の塊は、2 件までは正しく読め、3 件目からデータが足りなくなる。検査値は正しい。
        byte[] good = Write(new WordContext(false), [["あ", "い"], ["う", "え"]]);
        int first = BitConverter.ToInt32(good, 16), second = BitConverter.ToInt32(good, 28 + first);
        byte[] body = good[24..(24 + first)], next = good[(36 + first)..(36 + first + second)];
        Assert.Equal(good, SimpleFile.Wrap(1, model.Fingerprint, false, [(2, body), (2, next)]));
        byte[] bytes = SimpleFile.Wrap(1, model.Fingerprint, false, [(2, body), (90, next)]);
        var into = new List<string?> { "前からある" };
        var reader = new ContextStreamReader<string?>(new MemoryStream(bytes), model);
        Assert.True(reader.ReadBlock(into));
        Assert.Throws<InvalidDataException>(() => reader.ReadBlock(into));
        Assert.Equal(["前からある", "あ", "い"], into);
        Assert.Throws<InvalidOperationException>(() => reader.ReadBlock(into));
        Assert.Equal(3, into.Count);
        Assert.Throws<ArgumentNullException>(() => new ContextStreamReader<string?>(new MemoryStream(bytes), model).ReadBlock(null!));
    }

    [Fact]
    public void モデルをほかで使ったら次の塊で例外になる()
    {
        var sales = Samples.Sales(50);
        var block = sales.ToArray();
        Action<SaleContext>[] uses =
        [
            m => ContextCoder.Encode(sales[0], m), m => ContextCoder.Encode(sales, new ListContext<Sale>(m)), m => ContextCoder.Measure(sales[0], m),
            m => _ = new ContextStreamWriter<Sale>(new MemoryStream(), m), m => m.Reset(),
        ];
        foreach (var use in uses)
        {
            var model = new SaleContext();
            var writer = new ContextStreamWriter<Sale>(new MemoryStream(), model);
            writer.WriteBlock(block);
            use(model);
            Assert.Contains("ほかで使われました", Assert.Throws<InvalidOperationException>(() => writer.WriteBlock(block)).Message);
            Assert.Throws<InvalidOperationException>(writer.Complete);

            var independent = new ContextStreamWriter<Sale>(new MemoryStream(), model = new SaleContext(), independentBlocks: true);
            independent.WriteBlock(block);
            use(model);
            Assert.Throws<InvalidOperationException>(() => independent.WriteBlock(block));

            var stream = new MemoryStream(Write(new SaleContext(), [block, block]));
            var reader = new ContextStreamReader<Sale>(stream, model = new SaleContext());
            var all = new List<Sale>();
            reader.ReadBlock(all);
            use(model);
            Assert.Contains("ほかで使われました", Assert.Throws<InvalidOperationException>(() => reader.ReadBlock(all)).Message);
            Assert.Equal(50, all.Count);
        }
        // 子だけが初期化された場合と、塊を書いている最中に初期化された場合。
        var inner = new SaleContext();
        var outer = new ContextStreamWriter<List<Sale>>(new MemoryStream(), new ListContext<Sale>(inner));
        outer.WriteBlock([sales]);
        ContextCoder.Encode(sales[0], inner);
        Assert.Throws<InvalidOperationException>(() => outer.WriteBlock([sales]));

        var target = new MemoryStream();
        var self = new ContextStreamWriter<int>(target, new ResetsItself());
        self.WriteBlock([1, 2]);
        long length = target.Length;
        Assert.Throws<InvalidOperationException>(() => self.WriteBlock([1, 99, 2]));
        Assert.Equal(length, target.Length);
    }

    private sealed class ResetsItself : ContextModel<int>
    {
        private readonly IntModel _value;
        public ResetsItself() => _value = Integer();
        public override int Code<TC>(ref TC c, int v)
        {
            int x = (int)_value.Code(ref c, (ulong)v);
            if (x == 99) Reset();
            return x;
        }
    }

    [Fact]
    public void 古い計画のデータを読む()
    {
        var old = new PlannedText(1);
        byte[] bytes = Write(old, [["a", "b"], ["a"]]);
        Assert.Equal(["a", "b", "a"], Read(bytes, new PlannedText(3)));
        Assert.Contains("計画 1", Assert.Throws<InvalidDataException>(() => Read(bytes, new PlannedText(200))).Message);
        Assert.Throws<InvalidOperationException>(() => Read(bytes, new PlannedText(100)));          // ForPlan が違う番号のモデルを返す
        Assert.Throws<InvalidOperationException>(() => Write(new PlannedText(0), []));
        var target = new MemoryStream();
        Assert.Throws<InvalidOperationException>(() => new ContextStreamWriter<string>(target, new PlannedText(253)));
        Assert.Equal(0, target.Length);
    }

    private sealed class PlannedText : ContextModel<string>
    {
        private readonly byte _plan;
        private readonly TextModel _text;
        public PlannedText(byte plan) { _plan = plan; _text = Text(Math.Max(plan, (byte)1)); }
        public override byte Plan => _plan;
        public override ContextModel<string>? ForPlan(byte plan) => _plan switch { 100 => new PlannedText(2), 200 => null, _ => plan < _plan ? new PlannedText(plan) : null };
        public override string Code<TC>(ref TC c, string v) => _text.Code(ref c, v, _plan - 1);
    }

    [Fact]
    public void 上限を超える塊は書けないし読めない()
    {
        // 本体は 64 MiB まで。
        var writer = new ContextStreamWriter<int>(new MemoryStream(), new Filler());
        writer.WriteBlock([1000]);
        Assert.Contains("64 MiB", Assert.Throws<InvalidOperationException>(() => writer.WriteBlock([(64 << 18) + 4])).Message);
        writer.Dispose();
        // 復号後の大きさは、塊ごとに数え直す。
        var small = Enumerable.Range(0, 5).Select(i => Enumerable.Range(0, 30).Select(k => $"{i}-{k}").ToArray<string?>());
        byte[] bytes = Write<string?>(new WordContext(false), small);
        Assert.Equal(150, Read<string?>(bytes, new Limited(30 * 8 + 30 * 40)).Count);
        Assert.Throws<InvalidDataException>(() => Read<string?>(bytes, new Limited(30 * 8 + 30 * 24)));
        Assert.Throws<InvalidDataException>(() => Read<string?>(bytes, new Limited(30 * 8 - 1)));
    }

    /// <summary>決めた個数だけ、32 ビットの数を書く。</summary>
    private sealed class Filler : ContextModel<int>
    {
        public override int Code<TC>(ref TC c, int v) { for (int i = 0; i < v; i++) c.Raw(12345, 32); return v; }
    }

    private sealed class Limited(long bytes) : WordContextBase(false)
    {
        public override ContextLimits Limits => new(bytes, 0);
    }

    [Fact]
    public void 使えない引数は例外になる()
    {
        Assert.Throws<ArgumentNullException>(() => new ContextStreamWriter<Sale>(null!, new SaleContext()));
        Assert.Throws<ArgumentNullException>(() => new ContextStreamWriter<Sale>(new MemoryStream(), null!));
        Assert.Throws<ArgumentNullException>(() => new ContextStreamReader<Sale>(null!, new SaleContext()));
        Assert.Throws<ArgumentNullException>(() => new ContextStreamReader<Sale>(new MemoryStream(), null!));
        var target = new MemoryStream();
        Assert.Throws<ArgumentException>(() => new ContextStreamWriter<Customer>(target, new CustomerContext(), independentBlocks: true));
        Assert.Throws<ArgumentException>(() => new ContextStreamWriter<List<Customer>>(target, new ListContext<Customer>(new CustomerContext()), independentBlocks: true));
        Assert.Equal(0, target.Length);
    }
}
