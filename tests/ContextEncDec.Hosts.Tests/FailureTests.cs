using System.Buffers;
using ApexPack;
using ApexPack.Buffers;
using ContextEncDec.Hosts.Probe;
using ContextEncDec.Probe;
using MemoryPack;

namespace ContextEncDec.Hosts.Tests;

/// <summary>前後に大きいメンバーを置き、間に、途中で例外を出せる一覧を置く型。</summary>
[MemoryPackable, Packable]
public partial class Sandwich
{
    /// <summary>いくつにも分けて置く。書込み器が、配列を何度も継ぎ足した後の状態を作るためである。</summary>
    public byte[][] Before { get; set; } = [];

    [ContextPack<List<int>, FailureTests.Touchy>, Formatter(typeof(ApexContextFormatter<List<int>, FailureTests.Touchy>))]
    public List<int>? Items { get; set; }

    public byte[] After { get; set; } = [];
}

[MemoryPackable, Packable]
public partial class BrokenPriorBox
{
    [ContextPack<List<Sale>, FailureTests.BrokenPrior>, Formatter(typeof(ApexContextFormatter<List<Sale>, FailureTests.BrokenPrior>))]
    public List<Sale>? Sales { get; set; }
}

[MemoryPackable, Packable]
public partial class NestedBox
{
    [ContextPack<string, FailureTests.Nested>, Formatter(typeof(ApexContextFormatter<string, FailureTests.Nested>))]
    public string? Text { get; set; }
}

[MemoryPackable, Packable]
public partial class WordsBox
{
    [ContextPack<List<string>, FailureTests.Words>, Formatter(typeof(ApexContextFormatter<List<string>, FailureTests.Words>))]
    public List<string>? Words { get; set; }
}

/// <summary>例外の後、使い回し、安全の上限(仕様書 7.2、8.2、10 章)。</summary>
public class FailureTests
{
    /// <summary>負の値を書くと例外になる一覧。</summary>
    public sealed class Touchy : ContextModel<List<int>>
    {
        private readonly IntModel _count, _item;
        public Touchy() { _count = Integer(); _item = Integer(); }
        public override List<int> Code<TC>(ref TC c, List<int> v)
        {
            int count = checked((int)_count.Code(ref c, TC.IsDecoding ? 0 : (ulong)v.Count));
            c.Reserve(count, sizeof(int));
            var read = TC.IsDecoding ? new List<int>() : v;
            for (int i = 0; i < count; i++)
            {
                if (!TC.IsDecoding && v[i] < 0) throw new NotSupportedException("書けない値です。");
                int item = checked((int)_item.Code(ref c, TC.IsDecoding ? 0 : (ulong)v[i]));
                if (TC.IsDecoding) read.Add(item);
            }
            return read;
        }
    }

    private static List<int> Items(int count, int bad = -1) => [.. Enumerable.Range(0, count).Select(i => i == bad ? -1 : i * 7919 % 1_000_003)];

    private static byte[] Bytes(int count, int seed)
    {
        var bytes = new byte[count];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    // ---- 例外の後 ----

    [Fact]
    public void 書込みの例外の後も次の1通は正しく配列は二重に貸し出されない()
    {
        // 前に書く量で、共有の置き場から借りる配列の大きさと数が変わる。
        // ApexPack の書込み器は、262,144 バイトの配列から始め、足りなくなるたびに倍の配列を継ぎ足す。
        // 継ぎ足しが 2 回済んだ後に、一覧の途中で 3 回目が起きる場合(約 1.7〜1.8 MB)だけで見える誤りがあるので、その前後を細かく変える。
        int[] sizes = [0, 10, 255, 256, 5_000, 200_000, 700_000, 1_600_000, 1_660_000, 1_700_000, 1_740_000, 1_780_000, 1_820_000, 3_750_000, 5_000_000];
        foreach (int before in sizes)
        {
            foreach (int count in before is 5_000 or 5_000_000 ? new[] { 1, 40, 60_000 } : [60_000])
            {
                var good = new Sandwich { Before = [.. Bytes(before, 1).Chunk(3_000)], Items = Items(count), After = Bytes(300, 2) };
                var bad = new Sandwich { Before = good.Before, Items = Items(count, count - 1), After = good.After };
                byte[] expected = Serializer.Serialize(good), expectedMp = MemoryPackSerializer.Serialize(good);
                Assert.Throws<NotSupportedException>(() => Serializer.Serialize(bad));
                NoArrayIsLentTwice();
                Assert.Equal(expected, Serializer.Serialize(good));
                Assert.Throws<NotSupportedException>(() => Serializer.Serialize(new ArrayBufferWriter<byte>(), bad));
                NoArrayIsLentTwice();
                Assert.Throws<NotSupportedException>(() => MemoryPackSerializer.Serialize(bad));
                NoArrayIsLentTwice();
                Assert.Equal(expectedMp, MemoryPackSerializer.Serialize(good));
                Assert.Throws<NotSupportedException>(() => MemoryPackSerializer.Serialize(new ArrayBufferWriter<byte>(), bad));
                var buffer = new ArrayBufferWriter<byte>();
                MemoryPackSerializer.Serialize(buffer, good);
                Assert.Equal(expectedMp, buffer.WrittenSpan.ToArray());
                var back = Serializer.Deserialize<Sandwich>(expected);
                Assert.Equal(good.Items, back.Items);
                Assert.True(good.Before.SelectMany(b => b).SequenceEqual(back.Before.SelectMany(b => b)) && good.After.AsSpan().SequenceEqual(back.After));
            }
        }
    }

    /// <summary>共有の置き場から、どの大きさの配列も続けて借りて、同じ配列が 2 回出てこないことを確かめる。</summary>
    private static void NoArrayIsLentTwice()
    {
        List<byte[]> lent = [];
        for (int size = 64; size <= 8 << 20; size *= 2)
            for (int i = 0; i < (size > 1 << 20 ? 3 : 10); i++) lent.Add(ArrayPool<byte>.Shared.Rent(size));
        Assert.Equal(lent.Count, lent.Distinct(ReferenceEqualityComparer.Instance).Count());
        lent.ForEach(a => ArrayPool<byte>.Shared.Return(a));
    }

    [Fact]
    public void 書込み器は例外の所まで進んだ状態で戻る()
    {
        var bad = Items(500, 499);
        var writer = new BufferWriter(64);
        var tracker = new NullReferenceTracker();
        Exception? caught = null;
        try { ApexContextFormatter<List<int>, Touchy>.Write(ref writer, in bad, ref tracker); }
        catch (NotSupportedException e) { caught = e; }
        Assert.NotNull(caught);
        Assert.InRange(writer.BytesWritten, 500, 1500);
        writer.GetSpanRef(1) = 77;                                            // 戻った書込み器は、そのまま使える
        Assert.Equal(77, writer.ToArray()[^1]);
        writer.Dispose();

        // MemoryPack も同じ。例外の所までに書いた分の後ろに、続けて書ける。
        var buffer = new ArrayBufferWriter<byte>();
        using var state = MemoryPackWriterOptionalStatePool.Rent(MemoryPackSerializerOptions.Default);
        var second = new MemoryPackWriter<ArrayBufferWriter<byte>>(ref buffer, state);
        List<int>? items = bad;
        caught = null;
        try { default(MemoryPackContextFormatter<List<int>, Touchy>).Serialize(ref second, ref items); }
        catch (NotSupportedException e) { caught = e; }
        Assert.NotNull(caught);
        int written = second.WrittenCount;
        Assert.InRange(written, 500, 1500);
        second.WriteUnmanaged((byte)77);
        second.Flush();
        Assert.Equal((written + 1, 1, 77), (buffer.WrittenCount, buffer.WrittenSpan[0], buffer.WrittenSpan[^1]));
    }

    [Fact]
    public void すべての途中切れと破損で決まった例外だけが出る()
    {
        var good = new Sandwich { Before = [Bytes(12, 1), Bytes(8, 1)], Items = Items(60), After = Bytes(9, 2) };
        byte[] mp = MemoryPackSerializer.Serialize(good), ap = Serializer.Serialize(good);
        for (int length = 0; length < Math.Max(mp.Length, ap.Length); length++)
        {
            if (length < mp.Length)
            {
                Assert.True(Record.Exception(() => MemoryPackSerializer.Deserialize<Sandwich>(mp.AsSpan(0, length))) is InvalidDataException or MemoryPackSerializationException, $"MemoryPack {length}");
                Assert.True(Record.Exception(() => MemoryPackSerializer.Deserialize<Sandwich>(Hosts.Split(mp[..length], 3))) is InvalidDataException or MemoryPackSerializationException, $"MemoryPack 分割 {length}");
            }
            if (length < ap.Length)
            {
                var thrown = Record.Exception(() => Serializer.Deserialize<Sandwich>(ap.AsSpan(0, length)));
                Assert.True(thrown is InvalidDataException or InvalidOperationException or PackSecurityException, $"ApexPack {length} {thrown}");
            }
        }
        for (int at = 0; at < mp.Length; at++)
        {
            for (int bit = 0; bit < 8; bit++)
            {
                byte[] bytes = [.. mp];
                bytes[at] ^= (byte)(1 << bit);
                Assert.True(Record.Exception(() => MemoryPackSerializer.Deserialize<Sandwich>(bytes)) is null or InvalidDataException or MemoryPackSerializationException or OverflowException);
                if (at >= ap.Length) continue;
                bytes = [.. ap];
                bytes[at] ^= (byte)(1 << bit);
                var thrown = Record.Exception(() => Serializer.DeserializeSafe<Sandwich>(bytes, SecurityOptions.Default));
                Assert.True(thrown is null or InvalidDataException or InvalidOperationException or PackSecurityException or OverflowException, thrown?.ToString());
            }
        }
        // 何度失敗した後でも、次の 1 通は正しい。
        Assert.Equal(good.Items, MemoryPackSerializer.Deserialize<Sandwich>(mp)!.Items);
        Assert.Equal(good.Items, Serializer.Deserialize<Sandwich>(ap).Items);
        Assert.Equal((mp, ap), (MemoryPackSerializer.Serialize(good), Serializer.Serialize(good)), (a, b) => a.Item1.SequenceEqual(b.Item1) && a.Item2.SequenceEqual(b.Item2));
    }

    // ---- 計画番号 ----

    public sealed class Planned<TPlan> : ContextModel<string> where TPlan : struct
    {
        private readonly TextModel _text;
        public Planned() => _text = Text();
        public override byte Plan => PlanOf(typeof(TPlan));
        public override ContextModel<string>? ForPlan(byte plan) => plan == 9 ? new Planned<short>() : null;       // 9 と答えて、別の番号のモデルを返す
        public override string Code<TC>(ref TC c, string v) => _text.Code(ref c, v);
    }

    private static byte PlanOf(Type type) => type == typeof(byte) ? (byte)0 : type == typeof(int) ? (byte)253 : type == typeof(long) ? (byte)255 : type == typeof(short) ? (byte)252 : (byte)1;

    [Fact]
    public void 計画番号が範囲外のモデルでは1バイトも書かない()
    {
        Check<byte>();
        Check<int>();
        Check<long>();
        Assert.Equal(252, Write<short>().ToArray()[0]);

        static void Check<TPlan>() where TPlan : struct
        {
            for (int i = 0; i < 2; i++)                                        // 2 回目も同じ
            {
                var writer = new BufferWriter(64);
                var tracker = new NullReferenceTracker();
                string text = "あ";
                bool thrown = false;
                try { ApexContextFormatter<string, Planned<TPlan>>.Write(ref writer, in text, ref tracker); }
                catch (InvalidOperationException) { thrown = true; }
                Assert.Equal((true, 0), (thrown, writer.BytesWritten));
                writer.Dispose();
                var buffer = new ArrayBufferWriter<byte>();
                Assert.Throws<InvalidOperationException>(() => WriteMemory<TPlan>(buffer));
                Assert.Equal(0, buffer.WrittenCount);
            }
        }

        static ArraySegment<byte> Write<TPlan>() where TPlan : struct
        {
            var buffer = new ArrayBufferWriter<byte>();
            WriteMemory<TPlan>(buffer);
            return buffer.WrittenSpan.ToArray();
        }

        static void WriteMemory<TPlan>(ArrayBufferWriter<byte> buffer) where TPlan : struct
        {
            using var state = MemoryPackWriterOptionalStatePool.Rent(MemoryPackSerializerOptions.Default);
            var writer = new MemoryPackWriter<ArrayBufferWriter<byte>>(ref buffer, state);
            string? text = "あ";
            try { default(MemoryPackContextFormatter<string, Planned<TPlan>>).Serialize(ref writer, ref text); }
            finally { writer.Flush(); }
        }
    }

    [Fact]
    public void 知らない計画番号と作者の誤りは例外になる()
    {
        var sales = Hosts.NewReport(3);
        byte[] mp = MemoryPackSerializer.Serialize(sales), ap = Serializer.Serialize(sales);
        byte[] block = ContextCoder.Encode(sales.Sales!, new ListContext<Sale, SaleContext>());
        int atMp = mp.AsSpan().IndexOf(block) - 1, atAp = ap.AsSpan().IndexOf(block) - 1;
        Assert.Equal((1, 1), (mp[atMp], ap[atAp]));
        foreach (byte plan in new byte[] { 2, 9, 252, 253, 254, 255 })
        {
            mp[atMp] = ap[atAp] = plan;
            for (int i = 0; i < 2; i++)
            {
                Assert.Throws<InvalidDataException>(() => MemoryPackSerializer.Deserialize<Report>(mp));
                Assert.Throws<InvalidDataException>(() => Serializer.Deserialize<Report>(ap));
            }
        }
        mp[atMp] = ap[atAp] = 1;
        Assert.True(Hosts.Same(sales, MemoryPackSerializer.Deserialize<Report>(mp)!) && Hosts.Same(sales, Serializer.Deserialize<Report>(ap)));

        // ForPlan が、頼んだ番号と違うモデルを返した。
        string? text = null;
        Assert.Throws<InvalidOperationException>(() => FormatTests.ReadMemory(new byte[20].Select((_, i) => (byte)(i == 0 ? 9 : 0)).ToArray(), default(MemoryPackContextFormatter<string, Planned<float>>), ref text));
        Assert.Throws<InvalidOperationException>(() => { var reader = new SpanReader([9, 0, 0, 0, 0, 0, 0, 0, 0, 0]); FormatTests.ReadApex<string, Planned<float>>(ref reader); });
    }

    // ---- 壊れた事前学習 ----

    public sealed class BrokenPrior : ListContext<Sale, SaleContext>
    {
        private static readonly byte[] s_broken = Priors.Read("sales2.ctxprior")[..^1];
        protected override ReadOnlySpan<byte> Prior => s_broken;
        public override byte Plan => 2;
        public override ContextModel<List<Sale>>? ForPlan(byte plan) => plan == 1 ? new ListContext<Sale, SaleContext>() : null;
    }

    [Fact]
    public void 壊れた事前学習では何度呼んでも例外になる()
    {
        var box = new BrokenPriorBox { Sales = Samples.Sales(3) };
        for (int i = 0; i < 3; i++)
        {
            Assert.Throws<InvalidDataException>(() => MemoryPackSerializer.Serialize(box));
            Assert.Throws<InvalidDataException>(() => Serializer.Serialize(box));
        }
        box.Sales = null;                                                     // null のときは、モデルを使わない
        Assert.Null(Serializer.Deserialize<BrokenPriorBox>(Serializer.Serialize(box)).Sales);
    }

    // ---- 使い回し ----

    /// <summary>書いている途中に、同じ型をもう一度書く。</summary>
    public sealed class Nested : ContextModel<string>
    {
        private readonly TextModel _text;
        public Nested() => _text = Text();
        public override string Code<TC>(ref TC c, string v)
        {
            if (!TC.IsDecoding && v.Length > 1)
            {
                string shorter = v[1..];
                Assert.Equal(shorter, MemoryPackSerializer.Deserialize<NestedBox>(MemoryPackSerializer.Serialize(new NestedBox { Text = shorter }))!.Text);
                Assert.Equal(shorter, Serializer.Deserialize<NestedBox>(Serializer.Serialize(new NestedBox { Text = shorter })).Text);
            }
            return _text.Code(ref c, v);
        }
    }

    [Fact]
    public void 書いている途中に同じ型を書いてもよい()
    {
        var box = new NestedBox { Text = "いろはに" };
        byte[] block = ContextCoder.Encode(box.Text, new Nested());
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal([1, .. block], MemoryPackSerializer.Serialize(box)[1..]);
            Assert.Equal("いろはに", Serializer.Deserialize<NestedBox>(Serializer.Serialize(box)).Text);
        }
    }

    [Fact]
    public void 複数のスレッドで同時に使える()
    {
        var reports = Enumerable.Range(0, 8).Select(i => Hosts.NewReport(20 + i * 30, (ulong)i + 1)).ToArray();
        var expected = reports.Select(r => (Mp: MemoryPackSerializer.Serialize(r), Ap: Serializer.Serialize(r))).ToArray();
        Parallel.For(0, 2000, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
        {
            var report = reports[i % 8];
            Assert.Equal(expected[i % 8].Mp, MemoryPackSerializer.Serialize(report));
            Assert.Equal(expected[i % 8].Ap, Serializer.Serialize(report));
            Assert.True(Hosts.Same(report, MemoryPackSerializer.Deserialize<Report>(expected[i % 8].Mp)!));
            Assert.True(Hosts.Same(report, Serializer.Deserialize<Report>(expected[i % 8].Ap)));
        });
    }

    /// <summary>作られた回数を数える、文字列の一覧。2 番目の計画。</summary>
    public sealed class Words : ListContext<string>
    {
        /// <summary>属性の型には null の印を書けないので、null のない文字列として扱う。</summary>
        public static ContextModel<string> Item => new WordContext(false)!;
        [ThreadStatic] public static int Made, OldMade;
        public Words() : base(Item) => Made++;
        public override byte Plan => 2;
        public override ContextModel<List<string>>? ForPlan(byte plan) { if (plan == 1) OldMade++; return plan == 1 ? new ListContext<string>(Words.Item) : null; }
    }

    [Fact]
    public void 大きい1通の後だけモデルを捨てる()
    {
        // 1 件だけなら、書くときも読むときも作業用の領域は小さいまま。長い文字列では、文字列を覚える領域が 4 MiB を超える。
        List<string> small = ["短い", "文字列"], large = [.. Enumerable.Range(0, 5).Select(i => new string((char)('a' + i), 900_000))];
        byte[] smallBytes = MemoryPackSerializer.Serialize(new WordsBox { Words = small }), largeBytes = MemoryPackSerializer.Serialize(new WordsBox { Words = large });
        Assert.Equal(1, Made(() => { for (int i = 0; i < 5; i++) Round(smallBytes, small); }));
        Assert.Equal(1, Made(() => Round(largeBytes, large, times: 1)));       // 使い終わると捨てる
        Assert.Equal(2, Made(() => { Round(largeBytes, large, times: 1); Round(smallBytes, small, times: 3); }));

        // 古い計画のモデルの分も数える。
        byte[] oldSmall = Old(small), oldLarge = Old(large);
        Assert.Equal((1, 1), Counted(() => { for (int i = 0; i < 4; i++) Round(oldSmall, small, times: 1); }));
        Assert.Equal((2, 2), Counted(() => { Round(oldLarge, large, times: 1); Round(oldSmall, small, times: 3); }));

        static byte[] Old(List<string> words) => [1, 1, .. ContextCoder.Encode(words, new ListContext<string>(Words.Item))];
        static void Round(byte[] bytes, List<string> words, int times = 2) { for (int i = 0; i < times; i++) Assert.Equal(words, MemoryPackSerializer.Deserialize<WordsBox>(bytes)!.Words); }
        static int Made(Action action) => Counted(action).New;
        // 使い回しはスレッドごとなので、新しいスレッドで数える。
        static (int New, int Old) Counted(Action action)
        {
            (int, int) made = default;
            Exception? thrown = null;
            var thread = new Thread(() => { thrown = Record.Exception(action); made = (Words.Made, Words.OldMade); });
            thread.Start();
            thread.Join();
            Assert.Null(thrown);
            return made;
        }
    }

    [Fact]
    public void 例外のときもモデルを使い回しへ返す()
    {
        int made = 0;
        Exception? unexpected = null;
        byte[] good = MemoryPackSerializer.Serialize(new WordsBox { Words = ["a", "b"] });
        byte[] cut = good[..^2], unknown = [good[0], 77, .. good[2..]];
        var thread = new Thread(() => unexpected = Record.Exception(() =>
        {
            for (int i = 0; i < 5; i++)
            {
                Assert.ThrowsAny<Exception>(() => MemoryPackSerializer.Deserialize<WordsBox>(cut));
                Assert.ThrowsAny<Exception>(() => MemoryPackSerializer.Deserialize<WordsBox>(unknown));
                Assert.ThrowsAny<Exception>(() => Serializer.Deserialize<WordsBox>(cut));
                Assert.Equal(["a", "b"], MemoryPackSerializer.Deserialize<WordsBox>(good)!.Words!);
            }
            made = Words.Made;
        }));
        thread.Start();
        thread.Join();
        Assert.Null(unexpected);
        Assert.Equal(1, made);
    }

    // ---- 上限 ----

    /// <summary>引数のないコンストラクターを持つ、入れ子の型のモデル。</summary>
    public sealed class Tree : ContextModel<Node>
    {
        private readonly NodeContext _node;
        public Tree() => _node = Child(new NodeContext());
        public override Node Code<TC>(ref TC c, Node v) => _node.Code(ref c, v);
    }

    [Fact]
    public void ApexPackの上限も働く()
    {
        byte[] bytes = Serializer.Serialize(Hosts.NewReport(100));
        Assert.Equal(100, Serializer.DeserializeSafe<Report>(bytes, SecurityOptions.Default).Sales!.Count);
        Assert.Equal(100, Serializer.DeserializeSafe<Report>(bytes, Limits(elements: 100)).Sales!.Count);
        Assert.Throws<PackSecurityException>(() => Serializer.DeserializeSafe<Report>(bytes, Limits(elements: 99)));
        // 上限は 1 通の合計で数える。前の一覧の分も、後の一覧に引き継ぐ。
        byte[] two = Serializer.Serialize(new Pair { First = Items(60), Second = Items(50) });
        Assert.Equal(50, Serializer.DeserializeSafe<Pair>(two, Limits(elements: 110)).Second!.Count);
        Assert.Throws<PackSecurityException>(() => Serializer.DeserializeSafe<Pair>(two, Limits(elements: 109)));

        // 深さ。入れ子を抜けた分は戻す。
        byte[] deep = Serializer.Serialize(new Chain { Node = Node.Chain(20) });
        Assert.NotNull(Serializer.Deserialize<Chain>(deep).Node);
        int enough = Enumerable.Range(1, 64).First(d => Record.Exception(() => Serializer.DeserializeSafe<Chain>(deep, Limits(depth: d))) is null);
        Assert.InRange(enough, 19, 23);
        Assert.Throws<PackSecurityException>(() => Serializer.DeserializeSafe<Chain>(deep, Limits(depth: enough - 1)));
        Assert.NotNull(Serializer.DeserializeSafe<Chain>(Serializer.Serialize(new Chain { Node = Node.Chain(20), Again = Node.Chain(20) }), Limits(depth: enough)).Again);

        static SecurityOptions Limits(int elements = 10_000_000, int depth = 64) => new() { MaxDepth = depth, MaxTotalElements = elements, MaxCollectionLength = 10_000_000 };
    }

    // ---- MemoryPack の決まり ----

    [Fact]
    public void 参照を含まない構造体ではMemoryPackの属性が無視される()
    {
        // 仕様書 10.2 節の注意が、今の版でも事実であることを確かめる。
        Assert.Equal([5, 0, 0, 0], MemoryPackSerializer.Serialize(new Plain { Value = 5 }));
        Assert.NotEqual<byte>([1, 5, 0, 0, 0], MemoryPackSerializer.Serialize(new Numbers { Whole = 5 }));
    }
}

[MemoryPackable]
public partial struct Plain
{
    [ContextPack<int, FormatTests.Whole>] public int Value { get; set; }
}

[Packable]
public partial class Pair
{
    [Formatter(typeof(ApexContextFormatter<List<int>, FailureTests.Touchy>))] public List<int>? First { get; set; }
    [Formatter(typeof(ApexContextFormatter<List<int>, FailureTests.Touchy>))] public List<int>? Second { get; set; }
}

[Packable]
public partial class Chain
{
    [Formatter(typeof(ApexContextFormatter<Node, FailureTests.Tree>))] public Node? Node { get; set; }
    [Formatter(typeof(ApexContextFormatter<Node, FailureTests.Tree>))] public Node? Again { get; set; }
}
