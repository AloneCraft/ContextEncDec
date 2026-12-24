using System.Buffers;
using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using ContextEncDec;
using MemoryPack;

static class P
{
    static byte[] Brotli(byte[] d, int q, int win = 22) { var o = new byte[BrotliEncoder.GetMaxCompressedLength(d.Length)]; BrotliEncoder.TryCompress(d, o, out int n, q, win); return o[..n]; }
    static void Main(string[] a)
    {
        Console.WriteLine($"{System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription} AVX2={System.Runtime.Intrinsics.X86.Avx2.IsSupported}");
        string mode = a.Length > 0 ? a[0] : "all";
        if (mode is "all" or "prim") Primitive.Run();
        if (mode is "all" or "size") Size();
        if (mode is "all" or "speed") Speed();
        if (mode is "all" or "host") Host.Run();
        if (mode is "checks") Checks.Run();
        if (mode is "fixes") Fixes.Run();
        if (mode is "samples") Demo.Samples.Run().GetAwaiter().GetResult();
        if (mode is "recipes") Demo.Recipes.Run();
        if (mode is "embed") Embed.Run();
        if (mode is "extra") Extra.Run();
        if (mode is "hash") Extra.Hash();
        if (mode is "dump") Extra.Dump(a[1]);
        if (mode is "damage") Extra.Damage();
        if (mode is "select") Extra.Select();
    }
    static void Size()
    {
        var ctx = new ListContext<Order, OrderContext>(); var plain = new ListContext<Order, OrderPlain>(); var trained = new ListContext<Order, OrderContext>();
        Console.WriteLine($"状態の大きさ {ctx.StateBytes / 1024} KiB");
        foreach (int n in new[] { 1, 10, 100, 1000, 100_000 })
        {
            // 事前学習は同じ世界(顧客・商品の表)の前半、評価は後半。
            var all = OrderData.Make(n == 100_000 ? 100_000 : 20_000, 1); var l = n == 100_000 ? all : all.GetRange(16_000, n);
            byte[] mp = MemoryPackSerializer.Serialize(l), ap = ApexPack.Serializer.Serialize(l);
            byte[] prior = n == 100_000 ? [] : ContextCoder.Train(OrderData.Make(20_000, 1)[..15_000].Chunk(n).Select(q => q.ToList()).ToList(), trained);
            byte[] x = ContextCoder.Encode(l, ctx), y = ContextCoder.Encode(l, plain), z = ContextCoder.Encode(l, trained);
            foreach (var (bytes, model) in new[] { (x, (ContextModel<List<Order>>)ctx), (y, plain), (z, trained) })
                if (!MemoryPackSerializer.Serialize(ContextCoder.Decode(bytes, model, out int used)).AsSpan().SequenceEqual(mp) || used != bytes.Length) throw new Exception("往復不一致");
            Console.WriteLine($"n={n,6} MemoryPack {mp.Length,8} ApexPack {ap.Length,8} | +Brotli4 {Brotli(mp, 4).Length,8} +Brotli11 {Brotli(mp, 11, 24).Length,7} | 構造のみ {y.Length,8} 文脈 {x.Length,7} 文脈+事前学習 {(n == 100_000 ? 0 : z.Length),5} (学習結果 {prior.Length} B)");
        }
    }
    static void Speed()
    {
        var big = OrderData.Make(100_000); var ctx = new ListContext<Order, OrderContext>(); var enc = ContextCoder.Encode(big, ctx); var mpb = MemoryPackSerializer.Serialize(big); var bro = Brotli(mpb, 4);
        double te = 1e9, td = 1e9, tb = 1e9, tm = 1e9, tmd = 1e9, tbd = 1e9; var o = new byte[mpb.Length]; int N = big.Count;
        for (int r = 0; r < 8; r++)
        {
            long t = Stopwatch.GetTimestamp(); ContextCoder.Encode(big, ctx); te = Math.Min(te, Stopwatch.GetElapsedTime(t).TotalNanoseconds / N);
            t = Stopwatch.GetTimestamp(); ContextCoder.Decode(enc, ctx); td = Math.Min(td, Stopwatch.GetElapsedTime(t).TotalNanoseconds / N);
            t = Stopwatch.GetTimestamp(); Brotli(mpb, 4); tb = Math.Min(tb, Stopwatch.GetElapsedTime(t).TotalNanoseconds / N);
            t = Stopwatch.GetTimestamp(); BrotliDecoder.TryDecompress(bro, o, out _); tbd = Math.Min(tbd, Stopwatch.GetElapsedTime(t).TotalNanoseconds / N);
            t = Stopwatch.GetTimestamp(); MemoryPackSerializer.Serialize(big); tm = Math.Min(tm, Stopwatch.GetElapsedTime(t).TotalNanoseconds / N);
            t = Stopwatch.GetTimestamp(); MemoryPackSerializer.Deserialize<List<Order>>(mpb); tmd = Math.Min(tmd, Stopwatch.GetElapsedTime(t).TotalNanoseconds / N);
        }
        Console.WriteLine($"1件あたり 文脈: 符号化 {te:F0} 復号 {td:F0} ns | MemoryPack: 書込 {tm:F0} 読込 {tmd:F0} ns | Brotli4 の追加分: 圧縮 {tb:F0} 展開 {tbd:F0} ns");
        // 小さいメッセージ 1 件
        var one = new List<Order> { big[5] }; var w = new ArrayBufferWriter<byte>(4096); var m = new ListContext<Order, OrderContext>(); m.Reset(); double small = 1e9, smalld = 1e9; byte[] one1 = ContextCoder.Encode(one, m);
        for (int r = 0; r < 200; r++) { long t = Stopwatch.GetTimestamp(); for (int i = 0; i < 1000; i++) { w.ResetWrittenCount(); ContextCoder.Encode(ref w, one, m); } small = Math.Min(small, Stopwatch.GetElapsedTime(t).TotalNanoseconds / 1000); t = Stopwatch.GetTimestamp(); for (int i = 0; i < 1000; i++) ContextCoder.Decode(one1, m); smalld = Math.Min(smalld, Stopwatch.GetElapsedTime(t).TotalNanoseconds / 1000); }
        long a0 = GC.GetAllocatedBytesForCurrentThread(); for (int i = 0; i < 1000; i++) { w.ResetWrittenCount(); ContextCoder.Encode(ref w, one, m); } long al = GC.GetAllocatedBytesForCurrentThread() - a0;
        Console.WriteLine($"1件だけのメッセージ(状態 {m.StateBytes / 1024} KiB を毎回初期化): 符号化 {small:F0} ns 復号 {smalld:F0} ns 符号化1000回の確保 {al} B");
    }
}

static class Primitive
{
    public static void Run()
    {
        const int N = 1 << 20; var r = new Random(5);
        var bits = new byte[N]; var nib = new byte[N];
        for (int i = 0; i < N; i++) { bits[i] = r.NextDouble() < 0.1 ? (byte)1 : (byte)0; nib[i] = (byte)Math.Min(15, (int)(-3 * Math.Log(1 - r.NextDouble()))); }
        double hb = -(0.1 * Math.Log2(0.1) + 0.9 * Math.Log2(0.9)) * N / 8;
        var hist = new double[16]; foreach (var x in nib) hist[x]++; double hn = hist.Where(x => x > 0).Sum(x => -x * Math.Log2(x / N)) / 8;
        var buf = new ArrayBufferWriter<byte>(N * 2);
        double be = 1e9, bd = 1e9, ne = 1e9, nd = 1e9, te = 1e9, td = 1e9; int lb = 0, ln = 0, lt = 0; long alloc = 0;
        for (int k = 0; k < 25; k++)
        {
            buf.ResetWrittenCount(); long a0 = GC.GetAllocatedBytesForCurrentThread();
            long t = Stopwatch.GetTimestamp(); EncBits(bits, ref buf); be = Math.Min(be, Stopwatch.GetElapsedTime(t).TotalNanoseconds / N); lb = buf.WrittenCount;
            t = Stopwatch.GetTimestamp(); DecBits(bits, buf.WrittenSpan); bd = Math.Min(bd, Stopwatch.GetElapsedTime(t).TotalNanoseconds / N);
            buf.ResetWrittenCount();
            t = Stopwatch.GetTimestamp(); EncNib(nib, ref buf); ne = Math.Min(ne, Stopwatch.GetElapsedTime(t).TotalNanoseconds / N); ln = buf.WrittenCount;
            t = Stopwatch.GetTimestamp(); DecNib(nib, buf.WrittenSpan); nd = Math.Min(nd, Stopwatch.GetElapsedTime(t).TotalNanoseconds / N);
            buf.ResetWrittenCount();
            t = Stopwatch.GetTimestamp(); EncTree(nib, ref buf); te = Math.Min(te, Stopwatch.GetElapsedTime(t).TotalNanoseconds / N); lt = buf.WrittenCount;
            t = Stopwatch.GetTimestamp(); DecTree(nib, buf.WrittenSpan); td = Math.Min(td, Stopwatch.GetElapsedTime(t).TotalNanoseconds / N);
            alloc = GC.GetAllocatedBytesForCurrentThread() - a0;
        }
        Console.WriteLine($"2値(10%): 符号化 {be:F2} 復号 {bd:F2} ns/個  {lb} B (理論 {hb:F0})");
        Console.WriteLine($"16値SIMD: 符号化 {ne:F2} 復号 {nd:F2} ns/個  {ln} B (理論 {hn:F0})");
        Console.WriteLine($"16値を2値4回: 符号化 {te:F2} 復号 {td:F2} ns/個  {lt} B  確保 {alloc} B");
    }
    static void EncBits(byte[] s, ref ArrayBufferWriter<byte> w) { var e = new RangeEncoder<BufferSink<ArrayBufferWriter<byte>>>(new(ref w)); var m = BitModel.Uniform; foreach (var b in s) e.Bit(b, ref m); e.Finish(); }
    static void DecBits(byte[] s, ReadOnlySpan<byte> x) { var d = new RangeDecoder(x); var m = BitModel.Uniform; foreach (var b in s) if (d.Bit(0, ref m) != b) throw new Exception("bit"); if (d.Finish() != x.Length) throw new Exception("len"); }
    static void EncNib(byte[] s, ref ArrayBufferWriter<byte> w) { var e = new RangeEncoder<BufferSink<ArrayBufferWriter<byte>>>(new(ref w)); var m = Cdf16.Uniform(); foreach (var b in s) e.Symbol(b, ref m); e.Finish(); }
    static void DecNib(byte[] s, ReadOnlySpan<byte> x) { var d = new RangeDecoder(x); var m = Cdf16.Uniform(); foreach (var b in s) if (d.Symbol(0, ref m) != b) throw new Exception("nib"); if (d.Finish() != x.Length) throw new Exception("len"); }
    static void EncTree(byte[] s, ref ArrayBufferWriter<byte> w) { var e = new RangeEncoder<BufferSink<ArrayBufferWriter<byte>>>(new(ref w)); Span<BitModel> m = stackalloc BitModel[16]; m.Fill(BitModel.Uniform); foreach (var b in s) { int c = 1; for (int i = 3; i >= 0; i--) c = c << 1 | e.Bit(b >> i & 1, ref m[c]); } e.Finish(); }
    static void DecTree(byte[] s, ReadOnlySpan<byte> x) { var d = new RangeDecoder(x); Span<BitModel> m = stackalloc BitModel[16]; m.Fill(BitModel.Uniform); foreach (var b in s) { int c = 1; for (int i = 3; i >= 0; i--) c = c << 1 | d.Bit(0, ref m[c]); if ((c & 15) != b) throw new Exception("tree"); } if (d.Finish() != x.Length) throw new Exception("len"); }
}
