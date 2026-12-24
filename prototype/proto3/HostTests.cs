using System.Buffers;
using System.IO.Pipelines;
using ApexPack;
using MemoryPack;
namespace ContextEncDec;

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
            var ms = new MemoryStream(); using (var w = new ContextStreamWriter<Order>(ms, new OrderContext())) { foreach (var chunk in env.Orders!.Chunk(1000)) w.WriteBlock(chunk); w.Complete(); }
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
