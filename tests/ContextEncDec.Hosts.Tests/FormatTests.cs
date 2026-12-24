using System.Buffers;
using System.IO.Pipelines;
using ApexPack;
using ApexPack.Buffers;
using ContextEncDec.Hosts.Probe;
using ContextEncDec.Probe;
using MemoryPack;

namespace ContextEncDec.Hosts.Tests;

/// <summary>埋込みの形(仕様書 8.2 節)と、いろいろな書込み先と読込み元。</summary>
public class FormatTests
{
    private static readonly int[] s_counts = [0, 1, 3, 200, 3000];

    [Fact]
    public void メンバーは計画番号と塊になる()
    {
        foreach (int count in s_counts)
        {
            var report = Hosts.NewReport(count);
            byte[] block = ContextCoder.Encode(report.Sales!, new ListContext<Sale, SaleContext>());
            var empty = Hosts.NewReport(count);
            empty.Sales = null;
            // null のときの 1 バイト(0)を、番号と塊に置き換えた形になる。ほかのメンバーは変わらない。
            static bool Replaces(byte[] nothing, byte[] all, byte plan, byte[] block) =>
                Enumerable.Range(0, nothing.Length).Any(at => nothing[at] == 0 && all.AsSpan().SequenceEqual([.. nothing[..at], plan, .. block, .. nothing[(at + 1)..]]));
            Assert.True(Replaces(MemoryPackSerializer.Serialize(empty), MemoryPackSerializer.Serialize(report), 1, block));
            Assert.True(Replaces(Serializer.Serialize(empty), Serializer.Serialize(report), 1, block));

            var trained = new Report3 { Title = report.Title, Sales = report.Sales, Checksum = report.Checksum };
            byte[] trainedBlock = ContextCoder.Encode(report.Sales!, new SalesContext3());
            Assert.True(Replaces(MemoryPackSerializer.Serialize(empty), MemoryPackSerializer.Serialize(trained), 3, trainedBlock));
            Assert.True(Replaces(Serializer.Serialize(empty), Serializer.Serialize(trained), 3, trainedBlock));
        }
    }

    [Fact]
    public void 書込み先と読込み元が違っても同じ()
    {
        foreach (int count in s_counts)
        {
            var report = Hosts.NewReport(count);
            byte[] bytes = MemoryPackSerializer.Serialize(report);
            foreach (byte[] other in new[] { Buffered(b => MemoryPackSerializer.Serialize(b, report)), Stingily(b => MemoryPackSerializer.Serialize(b, report)), Piped(b => MemoryPackSerializer.Serialize(b, report)) })
                Assert.Equal(bytes, other);
            Assert.True(Hosts.Same(report, MemoryPackSerializer.Deserialize<Report>(bytes)!));
            foreach (int size in new[] { 1, 3, 13, 4096 }) Assert.True(Hosts.Same(report, MemoryPackSerializer.Deserialize<Report>(Hosts.Split(bytes, size))!));

            bytes = Serializer.Serialize(report);
            foreach (byte[] other in new[] { Buffered(b => Serializer.Serialize(b, report)), Stingily(b => Serializer.Serialize(b, report)), Piped(b => Serializer.Serialize(b, report)) })
                Assert.Equal(bytes, other);
            var span = new byte[bytes.Length];
            Assert.Equal(bytes.Length, Serializer.Serialize(span, in report));
            Assert.Equal(bytes, span);
            Assert.True(Hosts.Same(report, Serializer.Deserialize<Report>(bytes)));
            foreach (int size in new[] { 1, 3, 13, 4096 }) Assert.True(Hosts.Same(report, Serializer.Deserialize<Report>(Hosts.Split(bytes, size))));
        }
    }

    private static byte[] Buffered(Action<IBufferWriter<byte>> write)
    {
        var buffer = new ArrayBufferWriter<byte>(1);
        write(buffer);
        int first = buffer.WrittenCount;
        write(buffer);                                                        // 途中から続けて書いても同じ
        Assert.Equal(buffer.WrittenSpan[..first], buffer.WrittenSpan[first..]);
        return buffer.WrittenSpan[..first].ToArray();
    }

    private static byte[] Stingily(Action<IBufferWriter<byte>> write)
    {
        var buffer = new Hosts.Stingy();
        write(buffer);
        return buffer.Written;
    }

    private static byte[] Piped(Action<IBufferWriter<byte>> write)
    {
        var pipe = new Pipe(new PipeOptions(pauseWriterThreshold: 0, minimumSegmentSize: 64));
        write(pipe.Writer);
        pipe.Writer.Complete();
        Assert.True(pipe.Reader.TryRead(out var result));
        return result.Buffer.ToArray();
    }

    [Fact]
    public async Task Streamにも書ける()
    {
        var report = Hosts.NewReport(500);
        var stream = new MemoryStream();
        await MemoryPackSerializer.SerializeAsync(stream, report);
        Assert.Equal(MemoryPackSerializer.Serialize(report), stream.ToArray());
        stream.Position = 0;
        Assert.True(Hosts.Same(report, (await MemoryPackSerializer.DeserializeAsync<Report>(stream))!));
        stream = new MemoryStream();
        await Serializer.SerializeAsync(stream, report);
        Assert.Equal(Serializer.Serialize(report), stream.ToArray());
        stream.Position = 0;
        Assert.True(Hosts.Same(report, await Serializer.DeserializeAsync<Report>(stream)));
    }

    [Fact]
    public void 一覧や参照の保持の中でも使える()
    {
        Report[] reports = [Hosts.NewReport(3), new Report { Title = "空" }, Hosts.NewReport(40, 5), Hosts.NewReport(0)];
        Assert.True(MemoryPackSerializer.Deserialize<Report[]>(MemoryPackSerializer.Serialize(reports))!.Zip(reports).All(p => Hosts.Same(p.First, p.Second)));
        Assert.True(Serializer.Deserialize<Report[]>(Serializer.Serialize(reports)).Zip(reports).All(p => Hosts.Same(p.First, p.Second)));
        Assert.True(Hosts.Same(reports[2], Serializer.DeserializeWithReferences<Report>(Serializer.SerializeWithReferences(reports[2]))));
        Assert.True(Hosts.Same(reports[1], MemoryPackSerializer.Deserialize<Report>(MemoryPackSerializer.Serialize(reports[1]))!));
        Assert.True(Hosts.Same(reports[1], Serializer.Deserialize<Report>(Serializer.Serialize(reports[1]))));
    }

    // ---- 値型と null ----

    public sealed class Whole : ContextModel<int>
    {
        private readonly IntModel _n;
        public Whole() => _n = Integer();
        public override int Code<TC>(ref TC c, int v) => (int)_n.CodeSigned(ref c, v);
    }

    public sealed class Maybe : ContextModel<int?>
    {
        private readonly IntModel _n;
        public Maybe() => _n = Integer();
        public override int? Code<TC>(ref TC c, int? v) => (int)_n.CodeSigned(ref c, v.GetValueOrDefault());
    }

    [Fact]
    public void 値型ではnullになり得る型だけが番号0を読める()
    {
        foreach (int? value in new int?[] { null, 0, -5, int.MaxValue })
        {
            var box = new Numbers { Whole = value ?? 0, Maybe = value };
            var mp = MemoryPackSerializer.Deserialize<Numbers>(MemoryPackSerializer.Serialize(box))!;
            var ap = Serializer.Deserialize<Numbers>(Serializer.Serialize(box));
            Assert.Equal((box.Whole, box.Maybe, box.Whole, box.Maybe), (mp.Whole, mp.Maybe, ap.Whole, ap.Maybe));
        }
        byte[] zeros = new byte[20];
        int whole = 5;
        int? maybe = 5;
        // null のない型に null と書かれていたら、0 とは読まずに例外にする。
        Assert.Throws<InvalidDataException>(() => { var r = new SpanReader(zeros); ReadApex<int, Whole>(ref r); });
        Assert.Throws<InvalidDataException>(() => ReadMemory(zeros, new MemoryPackContextFormatter<int, Whole>(), ref whole));
        ReadMemory(zeros, new MemoryPackContextFormatter<int?, Maybe>(), ref maybe);
        Assert.Null(maybe);
        var reader = new SpanReader(zeros);
        Assert.Null(ReadApex<int?, Maybe>(ref reader));
        Assert.Equal(1, reader.Consumed);
    }

    internal static T ReadApex<T, TModel>(ref SpanReader reader) where TModel : ContextModel<T>, new()
    {
        var tracker = new NullReferenceTracker();
        var guard = new TrustedSecurityGuard();
        return ApexContextFormatter<T, TModel>.Read(ref reader, ref tracker, ref guard);
    }

    internal static void ReadMemory<T, TModel>(byte[] bytes, MemoryPackContextFormatter<T, TModel> formatter, ref T? value) where TModel : ContextModel<T>, new()
    {
        using var state = MemoryPackReaderOptionalStatePool.Rent(MemoryPackSerializerOptions.Default);
        var reader = new MemoryPackReader(bytes, state);
        formatter.Deserialize(ref reader, ref value);
    }

    // ---- 見本 ----

    private static string PathOf(string name) => Path.Combine(AppContext.BaseDirectory, "Golden", name);

    [Fact]
    public void 保存した見本を読める()
    {
        var sales = HostSamples.Sales;
        foreach (var (name, bytes) in HostSamples.All()) Assert.Equal(File.ReadAllBytes(PathOf(name)), bytes);
        byte[] one = File.ReadAllBytes(PathOf("plan1.mp")), two = File.ReadAllBytes(PathOf("plan2.mp")), three = File.ReadAllBytes(PathOf("plan3.mp"));
        // 新しい計画の型で、前の計画のデータを読む。
        Assert.Equal(("一", 11), Read(MemoryPackSerializer.Deserialize<Report2>(one)!));
        Assert.Equal(("二", 22), Read(MemoryPackSerializer.Deserialize<Report2>(two)!));
        Assert.Equal(("一", 11), Read3(MemoryPackSerializer.Deserialize<Report3>(one)!));
        Assert.Equal(("二", 22), Read3(MemoryPackSerializer.Deserialize<Report3>(two)!));
        Assert.Equal(("三", 33), Read3(MemoryPackSerializer.Deserialize<Report3>(three)!));
        // 交互に読んでも混ざらない。
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(("二", 22), Read3(MemoryPackSerializer.Deserialize<Report3>(two)!));
            Assert.Equal(three, MemoryPackSerializer.Serialize(new Report3 { Title = "三", Sales = sales, Checksum = 33 }));
            Assert.Equal(("一", 11), Read3(MemoryPackSerializer.Deserialize<Report3>(one)!));
        }
        one = File.ReadAllBytes(PathOf("plan1.ap")); two = File.ReadAllBytes(PathOf("plan2.ap")); three = File.ReadAllBytes(PathOf("plan3.ap"));
        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(("一", 11), Read(Serializer.Deserialize<Report2>(one)));
            Assert.Equal(("一", 11), Read3(Serializer.Deserialize<Report3>(one)));
            Assert.Equal(("二", 22), Read3(Serializer.Deserialize<Report3>(two)));
            Assert.Equal(("三", 33), Read3(Serializer.Deserialize<Report3>(three)));
        }

        (string, int) Read(Report2 r) { Assert.Equal(sales, r.Sales); return (r.Title, r.Checksum); }
        (string, int) Read3(Report3 r) { Assert.Equal(sales, r.Sales); return (r.Title, r.Checksum); }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("DOTNET_EnableAVX2")]
    [InlineData("DOTNET_EnableHWIntrinsic")]
    public async Task 環境を変えても同じ結果になる(string? turnOff) =>
        Assert.Equal(File.ReadAllLines(PathOf("results.txt")), await ProbeProcess.Run(turnOff));

    [Fact]
    public async Task 二回目からの書込みは確保しない() => Assert.Equal(["writes 735"], await ProbeProcess.Run("DOTNET_TieredCompilation", "allocations"));
}

[MemoryPackable, Packable]
public partial class Numbers
{
    [ContextPack<int, FormatTests.Whole>, Formatter(typeof(ApexContextFormatter<int, FormatTests.Whole>))] public int Whole { get; set; }
    [ContextPack<int?, FormatTests.Maybe>, Formatter(typeof(ApexContextFormatter<int?, FormatTests.Maybe>))] public int? Maybe { get; set; }
}
