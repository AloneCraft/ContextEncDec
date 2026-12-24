using System.Buffers;
using System.Buffers.Binary;
using System.IO.Pipelines;
using System.Runtime.CompilerServices;
using ApexPack;
using ApexPack.Buffers;
using MemoryPack;
namespace ContextEncDec;

/// <summary>スレッドごとに 1 個だけ持つ学習状態。再入時は新しく作る。</summary>
public static class ContextCache<TM> where TM : ContextModel, new()
{
    [ThreadStatic] private static TM? t_model;
    public static TM Rent() { var m = t_model ?? new TM(); t_model = null; m.Reset(); return m; }
    public static void Return(TM m) => t_model = m;
}

// ---- MemoryPack ----
public readonly struct MemoryPackContextFormatter<T, TM> : IMemoryPackFormatter<T> where TM : ContextModel<T>, new()
{
    public void Serialize<TB>(ref MemoryPackWriter<TB> writer, scoped ref T? value) where TB : IBufferWriter<byte>
    {
        if (value is null) { writer.WriteUnmanaged((byte)0); return; }
        writer.WriteUnmanaged((byte)1);
        var m = ContextCache<TM>.Rent();
        try {
        var e = new RangeEncoder<MemoryPackSink<TB>>(new(writer));   // 書込み器を預ける
        m.Code(ref e, value);
        e.Finish();
        writer = e.Sink.Writer;                                       // 書込み器を返してもらう
        } finally { ContextCache<TM>.Return(m); }          // 例外でも必ず返す(次の Rent が初期化する)
    }
    public void Deserialize(ref MemoryPackReader reader, scoped ref T? value)
    {
        if (reader.ReadUnmanaged<byte>() == 0) { value = default; return; }
        reader.GetRemainingSource(out var span, out var sequence);
        var m = ContextCache<TM>.Rent();
        try {
        var d = sequence.IsEmpty ? new RangeDecoder(span) : new RangeDecoder(sequence);
        value = m.Code(ref d, ContextCoder.Blank<T>());
        reader.Advance((int)d.Finish());
        } finally { ContextCache<TM>.Return(m); }          // 例外でも必ず返す(次の Rent が初期化する)
    }
}
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
public sealed class ContextPackAttribute<T, TM> : MemoryPackCustomFormatterAttribute<MemoryPackContextFormatter<T, TM>, T> where TM : ContextModel<T>, new()
{
    public override MemoryPackContextFormatter<T, TM> GetFormatter() => default;
}

// ---- ApexPack ----
public readonly struct ApexContextFormatter<T, TM> : IFormatter<T> where TM : ContextModel<T>, new()
{
    public static void Write<TW, TT>(ref TW writer, scoped in T value, ref TT tracker) where TW : struct, IPackBufferWriter, allows ref struct where TT : IReferenceTracker, allows ref struct
    {
        writer.GetSpanRef(1) = value is null ? (byte)0 : (byte)1;
        if (value is null) return;
        var m = ContextCache<TM>.Rent();
        try {
        var e = new RangeEncoder<ApexSink<TW>>(new(writer));
        m.Code(ref e, value);
        e.Finish();
        writer = e.Sink.Writer;
        } finally { ContextCache<TM>.Return(m); }          // 例外でも必ず返す(次の Rent が初期化する)
    }
    public static T Read<TR, TT, TG>(ref TR reader, ref TT tracker, ref TG guard) where TR : struct, IPackBufferReader, allows ref struct where TT : IReferenceTracker, allows ref struct where TG : ISecurityGuard, allows ref struct
    {
        if (reader.GetSpanRef(1) == 0) return default!;
        var m = ContextCache<TM>.Rent();
        try {
        TR ahead = reader;                                            // 先読み用の写し(位置だけの値)
        int left = reader.Remaining;
        var d = new RangeDecoder(System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(in ahead.GetSpanRef(left), left));
        T v = m.Code(ref d, ContextCoder.Blank<T>());
        reader.GetSpanRef((int)d.Finish());                           // 使った分だけ進める
        return v;
        } finally { ContextCache<TM>.Return(m); }          // 例外でも必ず返す(次の Rent が初期化する)
    }
}

// ---- Stream ----
/// <summary>[長さ 4 バイト][本体] の繰返し。長さ 0 が終わり。学習状態は塊をまたいで引き継ぐ。</summary>
public sealed class ContextStreamWriter<T>(Stream stream, ContextModel<T> model, int blockBytes = 64 * 1024) : IDisposable
{
    private byte[] _buffer = ArrayPool<byte>.Shared.Rent(blockBytes * 2); private bool _started;
    public void WriteBlock(ReadOnlySpan<T> items)
    {
        if (!_started) { model.Reset(); _started = true; }
        var sink = new FixedWriter(_buffer, 8);
        var e = new RangeEncoder<BufferSink<FixedWriter>>(new(ref sink));
        foreach (var v in items) model.Code(ref e, v);
        e.Finish();
        _buffer = sink.Buffer;
        BinaryPrimitives.WriteInt32LittleEndian(_buffer, sink.Written - 8); BinaryPrimitives.WriteInt32LittleEndian(_buffer.AsSpan(4), items.Length);
        stream.Write(_buffer, 0, sink.Written);
    }
    public void Dispose() { stream.Write(stackalloc byte[8]); ArrayPool<byte>.Shared.Return(_buffer); }
    private struct FixedWriter(byte[] buffer, int start) : IBufferWriter<byte>
    {
        public byte[] Buffer = buffer; public int Written = start;
        public void Advance(int n) => Written += n;
        public Span<byte> GetSpan(int hint = 0) { if (Buffer.Length - Written < hint) { var b = ArrayPool<byte>.Shared.Rent(Buffer.Length * 2); Buffer.AsSpan(0, Written).CopyTo(b); ArrayPool<byte>.Shared.Return(Buffer); Buffer = b; } return Buffer.AsSpan(Written); }
        public Memory<byte> GetMemory(int hint = 0) => throw new NotSupportedException();
    }
}
public sealed class ContextStreamReader<T>(Stream stream, ContextModel<T> model)
{
    private byte[] _buffer = new byte[4096]; private bool _started;
    public bool ReadBlock(List<T> into)
    {
        if (!_started) { model.Reset(); _started = true; }
        stream.ReadExactly(_buffer, 0, 8);
        int n = BinaryPrimitives.ReadInt32LittleEndian(_buffer), count = BinaryPrimitives.ReadInt32LittleEndian(_buffer.AsSpan(4));
        if (n == 0) return false;
        if (n is < 0 or > 1 << 26) throw new InvalidDataException("塊の長さが範囲外です。");
        if (_buffer.Length < n) _buffer = new byte[n];
        stream.ReadExactly(_buffer, 0, n);
        var d = new RangeDecoder(_buffer.AsSpan(0, n));
        for (int i = 0; i < count; i++) into.Add(model.Code(ref d, ContextCoder.Blank<T>()));
        if (d.Finish() != n) throw new InvalidDataException("塊の終わりが合いません。");
        return true;
    }
}

[MemoryPackable, Packable]
public partial class Envelope
{
    public int Version { get; set; }
    [ContextPack<List<Order>, ListContext<Order, OrderContext>>]
    [Formatter(typeof(ApexContextFormatter<List<Order>, ListContext<Order, OrderContext>>))]
    public List<Order>? Orders { get; set; }
    public string Footer { get; set; } = "";
}
[MemoryPackable, Packable]
public partial class PlainEnvelope { public int Version { get; set; } public List<Order>? Orders { get; set; } public string Footer { get; set; } = ""; }

public static class Host
{
    static void Check(Envelope a, Envelope b, string what) { if (a.Version != b.Version || a.Footer != b.Footer || !MemoryPackSerializer.Serialize(a.Orders).AsSpan().SequenceEqual(MemoryPackSerializer.Serialize(b.Orders))) throw new Exception(what); }
    public static void Run()
    {
        foreach (int n in new[] { 0, 1, 7, 300, 5000 })
        {
            var env = new Envelope { Version = 42, Orders = OrderData.Make(n, 9), Footer = "終わり" };
            byte[] mp = MemoryPackSerializer.Serialize(env), ap = ApexPack.Serializer.Serialize(env);
            Check(env, MemoryPackSerializer.Deserialize<Envelope>(mp)!, "mp"); Check(env, ApexPack.Serializer.Deserialize<Envelope>(ap), "ap");
            // とびとびの入力(1〜13 バイトごとに分割)
            foreach (int cut in new[] { 1, 3, 13 }) { var seq = Split(mp, cut); Check(env, MemoryPackSerializer.Deserialize<Envelope>(seq)!, "mp 分割"); }
            // 別の書込み先でも同じバイト列
            var abw = new ArrayBufferWriter<byte>(); MemoryPackSerializer.Serialize(abw, env); if (!abw.WrittenSpan.SequenceEqual(mp)) throw new Exception("mp 書込み先違い");
            var pipe = new Pipe(new PipeOptions(pauseWriterThreshold: 0)); MemoryPackSerializer.Serialize(pipe.Writer, env); pipe.Writer.Complete(); pipe.Reader.TryRead(out var rr); if (!rr.Buffer.ToArray().AsSpan().SequenceEqual(mp)) throw new Exception("pipe"); Check(env, MemoryPackSerializer.Deserialize<Envelope>(rr.Buffer)!, "pipe 読");
            var pe = new PlainEnvelope { Version = 42, Orders = env.Orders, Footer = env.Footer };
            // 確保量: 書込み先を使い回したときの追加分
            for (int i = 0; i < 50; i++) { abw.ResetWrittenCount(); MemoryPackSerializer.Serialize(abw, env); MemoryPackSerializer.Serialize(abw, pe); }
            abw.ResetWrittenCount(); long t0 = GC.GetAllocatedBytesForCurrentThread(); for (int i = 0; i < 100; i++) { abw.ResetWrittenCount(); MemoryPackSerializer.Serialize(abw, env); } long t1 = GC.GetAllocatedBytesForCurrentThread(); for (int i = 0; i < 100; i++) { abw.ResetWrittenCount(); MemoryPackSerializer.Serialize(abw, pe); } long t2 = GC.GetAllocatedBytesForCurrentThread();
            var ms = new MemoryStream(); using (var w = new ContextStreamWriter<Order>(ms, new OrderContext())) foreach (var chunk in env.Orders!.Chunk(1000)) w.WriteBlock(chunk);
            ms.Position = 0; var back = new List<Order>(); var r = new ContextStreamReader<Order>(ms, new OrderContext()); while (r.ReadBlock(back)) { } Check(env, new Envelope { Version = 42, Orders = back, Footer = env.Footer }, "stream");
            Console.WriteLine($"n={n,5} MemoryPack 素 {MemoryPackSerializer.Serialize(pe).Length,7} → 文脈 {mp.Length,6} | ApexPack 素 {ApexPack.Serializer.Serialize(pe).Length,7} → 文脈 {ap.Length,6} | Stream {ms.Length,6} | 書込み100回の確保 文脈 {t1 - t0} B / 素 {t2 - t1} B");
        }
        // 途中で切れた入力は、すべての切れ目で例外になること。追加の確保も小さいままであること。
        { var full = MemoryPackSerializer.Serialize(new Envelope { Version = 1, Orders = OrderData.Make(500, 3), Footer = "x" }); int bad = 0; long worst = 0; for (int cut = 5; cut < full.Length; cut++) { long a0 = GC.GetAllocatedBytesForCurrentThread(); try { MemoryPackSerializer.Deserialize<Envelope>(full.AsSpan(0, cut)); bad++; } catch (Exception e) when (e is InvalidDataException or MemoryPackSerializationException) { } worst = Math.Max(worst, GC.GetAllocatedBytesForCurrentThread() - a0); }
          Console.WriteLine($"途中で切った入力 {full.Length - 5} 通り: 見逃し {bad} 件、1回の最大確保 {worst} B"); }
        // 展開爆弾: 同じ値の繰返しは 1 件あたり何ビットまで縮むか
        { var same = Enumerable.Repeat(new Order { Id = 0, Sku = "A" }, 1_000_000).ToList(); var x = ContextCoder.Encode(same, new ListContext<Order, OrderContext>()); Console.WriteLine($"同一の100万件 → {x.Length} B({MemoryPackSerializer.Serialize(same).Length / (double)x.Length:F0} 倍に展開)"); }
        // 壊れた入力: 落ちずに例外か、別の値として終わること(無限ループ・範囲外アクセスがないこと)
        var good = MemoryPackSerializer.Serialize(new Envelope { Version = 1, Orders = OrderData.Make(200, 3), Footer = "x" }); var rnd = new Random(7); int threw = 0, ok = 0; var kinds = new SortedDictionary<string, int>();
        for (int i = 0; i < 20000; i++) { var b = (byte[])good.Clone(); int k = rnd.Next(1, 4); while (k-- > 0) b[rnd.Next(5, b.Length)] = (byte)rnd.Next(256); if (rnd.Next(3) == 0) b = b[..rnd.Next(6, b.Length)]; try { MemoryPackSerializer.Deserialize<Envelope>(b); ok++; } catch (Exception ex) { threw++; kinds[ex.GetType().Name] = kinds.GetValueOrDefault(ex.GetType().Name) + 1; } }
        Console.WriteLine($"壊れた入力 20000 件: 例外 {threw} / 別の値で終了 {ok}  {string.Join(", ", kinds.Select(x => $"{x.Key}={x.Value}"))}");
    }
    sealed class Seg : ReadOnlySequenceSegment<byte> { public Seg(ReadOnlyMemory<byte> m, long i) { Memory = m; RunningIndex = i; } public Seg Append(ReadOnlyMemory<byte> m) { var s = new Seg(m, RunningIndex + Memory.Length); Next = s; return s; } }
    static ReadOnlySequence<byte> Split(byte[] b, int size) { var f = new Seg(b.AsMemory(0, Math.Min(size, b.Length)), 0); var l = f; for (int i = size; i < b.Length; i += size) l = l.Append(b.AsMemory(i, Math.Min(size, b.Length - i))); return new(f, 0, l, l.Memory.Length); }
}
