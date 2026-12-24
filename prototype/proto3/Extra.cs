using System.Buffers;
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using ContextEncDec;
using MemoryPack;

/// <summary>わざと間違えたモデル: 文脈に「読んだ値」ではなく v の値を使っている。</summary>
public sealed class WrongContext : ContextModel<Order>
{
    private readonly SymbolModel _country, _currency;
    public WrongContext() { _country = Symbols(8); _currency = Symbols(7, 8); }
    public override Order Code<TCoder>(ref TCoder c, Order v)
    {
        var country = (Country)_country.Code(ref c, (int)v.Country);
        var currency = (Currency)_currency.Code(ref c, (int)v.Currency, (int)v.Country);   // 誤り: country を使うべき
        return TCoder.IsDecoding ? new Order { Country = country, Currency = currency } : v;
    }
}

/// <summary>低レベル: 符号化と復号を別々に書く例。</summary>
public static class LowLevel
{
    public static byte[] Encode(ReadOnlySpan<byte> text)
    {
        var output = new ArrayBufferWriter<byte>();
        var hi = new Cdf16[256]; var lo = new Cdf16[256 * 16];
        Array.Fill(hi, Cdf16.Uniform()); Array.Fill(lo, Cdf16.Uniform());
        var e = new RangeEncoder<BufferSink<ArrayBufferWriter<byte>>>(new(ref output));
        int prev = 0;                                            // 文脈 = 直前の 1 バイト
        foreach (byte b in text)
        {
            e.Symbol(b >> 4, ref hi[prev]);
            e.Symbol(b & 15, ref lo[prev * 16 + (b >> 4)]);
            prev = b;
        }
        e.Finish();
        return output.WrittenSpan.ToArray();
    }
    public static byte[] Decode(ReadOnlySpan<byte> input, int length)
    {
        var text = new byte[length];
        var hi = new Cdf16[256]; var lo = new Cdf16[256 * 16];
        Array.Fill(hi, Cdf16.Uniform()); Array.Fill(lo, Cdf16.Uniform());
        var d = new RangeDecoder(input);
        int prev = 0;                                            // 符号化側と同じ手順で同じ文脈を作る
        for (int i = 0; i < length; i++)
        {
            int h = d.Symbol(0, ref hi[prev]);
            int b = h << 4 | d.Symbol(0, ref lo[prev * 16 + h]);
            text[i] = (byte)b; prev = b;
        }
        d.Finish();
        return text;
    }
}

[MemoryPackable] public partial class FileEntry { public string Directory { get; set; } = ""; public string Name { get; set; } = ""; public string Extension { get; set; } = ""; public long Length { get; set; } public long Modified { get; set; } }
public class FileContext : ContextModel<FileEntry>
{
    private readonly FlagModel _sameDir; private readonly TextModel _dir, _name, _ext; private readonly IntModel _length, _time; private readonly Kept<string> _prevDir; private readonly Kept<long> _prevTime; private readonly Kept<int> _prevExt;
    public FileContext() : this(false) { }
    protected FileContext(bool repeats) { _sameDir = Flag(); _dir = Text(1, repeats); _name = Text(1, repeats); _ext = Text(17); _length = Integer(16); _time = Integer(2); _prevDir = Keep(""); _prevTime = Keep(0L); _prevExt = Keep(16); }
    public override FileEntry Code<TC>(ref TC c, FileEntry v)
    {
        bool same = _sameDir.Code(ref c, !TC.IsDecoding && v.Directory == _prevDir.Value);
        string dir = same ? _prevDir.Value : _dir.Code(ref c, v.Directory);
        string ext = _ext.Code(ref c, v.Extension, _prevExt.Value);
        int e = 0; foreach (char ch in ext) e = e * 31 + ch; e &= 15;
        string name = _name.Code(ref c, v.Name);
        long len = (long)_length.Code(ref c, (ulong)v.Length, e);
        long time = _prevTime.Value + _time.CodeSigned(ref c, v.Modified - _prevTime.Value, same ? 1 : 0);
        _prevDir.Value = dir; _prevTime.Value = time; _prevExt.Value = e;
        return TC.IsDecoding ? new FileEntry { Directory = dir, Name = name, Extension = ext, Length = len, Modified = time } : v;
    }
}
public sealed class FileMatch : FileContext { public FileMatch() : base(true) { } }

public static class Extra
{
    /// <summary>符号化 → 復号 → 再符号化が同じバイト列になるかを確かめる。</summary>
    public static bool VerifyRoundTripOnly<T>(T value, ContextModel<T> m) { try { var a = ContextCoder.Encode(value, m); var b = ContextCoder.Encode(ContextCoder.Decode(a, m), m); return a.AsSpan().SequenceEqual(b); } catch (InvalidDataException) { return false; } }
    public static bool Verify<T>(T value, ContextModel<T> m) { try { ContextCoder.Verify(value, m, (a, b) => MemoryPackSerializer.Serialize(a).AsSpan().SequenceEqual(MemoryPackSerializer.Serialize(b))); return true; } catch (InvalidOperationException) { return false; } }
    static byte[] Brotli(byte[] d, int q) { var o = new byte[BrotliEncoder.GetMaxCompressedLength(d.Length)]; BrotliEncoder.TryCompress(d, o, out int n, q, 24); return o[..n]; }
    public static void Hash() => Console.WriteLine($"{System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription} AVX2={System.Runtime.Intrinsics.X86.Avx2.IsSupported} V256={System.Runtime.Intrinsics.Vector256.IsHardwareAccelerated} 出力の指紋 {Convert.ToHexString(SHA256.HashData(ContextCoder.Encode(OrderData.Make(20000, 4), new ListContext<Order, OrderContext>())))[..16]}");
    public static void Run()
    {
        var o = OrderData.Make(50, 2);
        Console.WriteLine($"往復だけの検査: 正 {o.All(x => VerifyRoundTripOnly(x, new OrderContext()))} 誤 {o.All(x => VerifyRoundTripOnly(x, new WrongContext()))} | 文脈番号も比べる検査: 正 {o.All(x => Verify(x, new OrderContext()))} 誤 {o.All(x => Verify(x, new WrongContext()))}(false が検出)");
        var text = System.Text.Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("the quick brown fox jumps over the lazy dog. ", 40))); if (!LowLevel.Decode(LowLevel.Encode(text), text.Length).AsSpan().SequenceEqual(text)) throw new Exception("low"); Console.WriteLine($"低レベルの例: {text.Length} → {LowLevel.Encode(text).Length} B");
        // 実データ: SDK フォルダーのファイル一覧
        var files = new DirectoryInfo(@"C:\Program Files\dotnet").EnumerateFiles("*", SearchOption.AllDirectories).OrderBy(f => f.DirectoryName, StringComparer.Ordinal).ThenBy(f => f.Name, StringComparer.Ordinal)
            .Select(f => new FileEntry { Directory = f.DirectoryName!, Name = Path.GetFileNameWithoutExtension(f.Name), Extension = f.Extension, Length = f.Length, Modified = new DateTimeOffset(f.LastWriteTimeUtc).ToUnixTimeSeconds() }).ToList();
        foreach (int n in new[] { 20, 200, files.Count }) { var l = files.GetRange(files.Count / 2 - (n == files.Count ? files.Count / 2 : 0), n); var mp = MemoryPackSerializer.Serialize(l); var m = new ListContext<FileEntry, FileContext>(); var x = ContextCoder.Encode(l, m); if (!MemoryPackSerializer.Serialize(ContextCoder.Decode(x, m)).AsSpan().SequenceEqual(mp)) throw new Exception("file"); Console.WriteLine($"実データ(ファイル一覧) n={n,6}: MemoryPack {mp.Length,8} +Brotli4 {Brotli(mp, 4).Length,7} +Brotli11 {Brotli(mp, 11).Length,7} 文脈 {x.Length,7} 文脈+繰返し予想 {Matched(l, mp),7}"); }
        // 1 件ごとの呼出し: 基底型越し(仮想)と具象型
        var big = OrderData.Make(50_000); double tv = 1e9, tc = 1e9; var w = new ArrayBufferWriter<byte>(4 << 20);
        for (int r = 0; r < 12; r++) { tv = Math.Min(tv, Virtual(big, new OrderContext(), w)); tc = Math.Min(tc, Direct(big, new OrderContext(), w)); }
        Console.WriteLine($"1件の呼出し: 基底型越し {tv:F0} ns / 具象型 {tc:F0} ns");
    }
    static int Matched(List<FileEntry> l, byte[] mp) { var m = new ListContext<FileEntry, FileMatch>(); var x = ContextCoder.Encode(l, m); if (!MemoryPackSerializer.Serialize(ContextCoder.Decode(x, m)).AsSpan().SequenceEqual(mp)) throw new Exception("match"); return x.Length; }
    static double Virtual(List<Order> l, ContextModel<Order> m, ArrayBufferWriter<byte> w) { m.Reset(); w.ResetWrittenCount(); long t = Stopwatch.GetTimestamp(); var e = new RangeEncoder<BufferSink<ArrayBufferWriter<byte>>>(new(ref w)); foreach (var o in l) m.Code(ref e, o); e.Finish(); return Stopwatch.GetElapsedTime(t).TotalNanoseconds / l.Count; }
    static double Direct(List<Order> l, OrderContext m, ArrayBufferWriter<byte> w) { m.Reset(); w.ResetWrittenCount(); long t = Stopwatch.GetTimestamp(); var e = new RangeEncoder<BufferSink<ArrayBufferWriter<byte>>>(new(ref w)); foreach (var o in l) m.Code(ref e, o); e.Finish(); return Stopwatch.GetElapsedTime(t).TotalNanoseconds / l.Count; }

    // ---- データからの文脈選び。物差しは、本番と同じ表と学習規則で測った符号長(CostCoder) ----
    sealed record Column(string Name, int Kinds, int[] Values, bool Target = true);
    sealed record Parent(string Name, int Kinds, int[] Values);
    const int MaxContexts = 4096;

    public static void Select()
    {
        const int N = 20_000; var d = OrderData.Make(2 * N, 11); var skus = d.Select(o => o.Sku).Distinct().Order(StringComparer.Ordinal).ToList(); var id = skus.Select((x, i) => (x, i)).ToDictionary(x => x.x, x => x.i);
        Column Col(string n, int k, Func<Order, int> f) => new(n, k, d.Select(f).ToArray(), k <= 16);
        Search("注文", N, [Col("顧客", 512, o => o.CustomerId), Col("国", 8, o => (int)o.Country), Col("通貨", 7, o => (int)o.Currency), Col("商品", skus.Count, o => id[o.Sku]), Col("数量", 16, o => Math.Min(o.Quantity, 15)), Col("状態", 6, o => (int)o.Status), Col("支払済", 2, o => o.Paid ? 1 : 0)],
            [new("案:商品番号の先頭文字", 26, d.Select(o => o.Sku[0] - 'A').ToArray()), new("案:曜日", 7, d.Select(o => (int)(o.TimeSeconds / 86400 % 7)).ToArray()), new("案:時間帯", 24, d.Select(o => (int)(o.TimeSeconds / 3600 % 24)).ToArray())], proposalsFrom: 4);
        var r = new Random(3); int[] A = R(4), B = R(4), U = R(16), X = A.Zip(B, (p, q) => r.NextDouble() < 0.05 ? r.Next(4) : (p + q) % 4).ToArray(); int[] R(int k) => Enumerable.Range(0, 2 * N).Select(_ => r.Next(k)).ToArray();
        Search("2 本そろって効く例", N, [new("A", 4, A), new("B", 4, B), new("乱数16", 16, U), new("X=A+B", 4, X)], [], 0);
        // 余計な親の損
        foreach (int kinds in new[] { 0, 16, 64 })
        {
            double sum = 0; for (int s = 0; s < 20; s++) { var q = new Random(100 + s); int[] p = new int[10_000], y = new int[10_000], z = new int[10_000]; for (int i = 0; i < y.Length; i++) { p[i] = Skew(); y[i] = q.NextDouble() < 0.7 ? p[i] : Skew(); z[i] = q.Next(Math.Max(1, kinds)); } int Skew() => (int)(5 * Math.Pow(q.NextDouble(), 1.6)); var parent = kinds == 0 ? new Parent("本当", 5, p) : new Parent("無関係", kinds, z); sum += Bits(y, 5, [parent], 0, y.Length) - Bits(y, 5, [], 0, y.Length); }
            Console.WriteLine($"  5 種類・1 万件の項目に足した親({(kinds == 0 ? "本当の親" : $"無関係な {kinds} 種類")}): {sum / 20:+0;-0} ビット(20 回の平均)");
        }
    }
    static void Search(string title, int n, Column[] cols, Parent[] proposals, int proposalsFrom)
    {
        Console.WriteLine($"[{title}] 学習用 {n} 件・検証用 {n} 件"); var sw = Stopwatch.StartNew(); double min = Math.Max(16, 0.002 * n);
        for (int f = 0; f < cols.Length; f++)
        {
            var c = cols[f]; if (!c.Target) { Console.WriteLine($"  {c.Name}: 種類が多いので、この試作の対象外"); continue; }
            var cand = new List<Parent>(); for (int g = 0; g < f; g++) cand.Add(new(cols[g].Name, cols[g].Kinds, cols[g].Values)); for (int g = 0; g < cols.Length; g++) cand.Add(new("前の" + cols[g].Name, cols[g].Kinds + 1, cols[g].Values.Prepend(cols[g].Kinds).Take(cols[g].Values.Length).ToArray())); if (f >= proposalsFrom) cand.AddRange(proposals);
            var chosen = new List<Parent>(); double alone = Bits(c.Values, c.Kinds, chosen, 0, n), best = alone, uniform = n * Math.Log2(c.Kinds);
            while (true)
            {
                Parent[]? pick = null; double b = best - min;
                foreach (var p in cand) Try([p]); if (pick is null) { b = best - 2 * min; for (int i = 0; i < cand.Count; i++) for (int j = i + 1; j < cand.Count; j++) Try([cand[i], cand[j]]); }
                if (pick is null) break; chosen.AddRange(pick); best = b;
                void Try(Parent[] add) { if (add.Any(chosen.Contains) || chosen.Concat(add).Aggregate(1L, (x, q) => x * q.Kinds) > MaxContexts) return; double x = Bits(c.Values, c.Kinds, [.. chosen, .. add], 0, n); if (x < b) { b = x; pick = add; } }
            }
            foreach (var p in chosen.ToArray()) if (Bits(c.Values, c.Kinds, chosen.Where(q => q != p).ToList(), n, n) <= Bits(c.Values, c.Kinds, chosen, n, n)) chosen.Remove(p);      // 検証用で縮まない親は外す
            double va = Bits(c.Values, c.Kinds, [], n, n) / n, vb = Bits(c.Values, c.Kinds, chosen, n, n) / n; bool raw = chosen.Count == 0 && uniform <= alone;
            Console.WriteLine($"  {c.Name}: 文脈なし {va:F3} → {(raw ? $"一様 {Math.Log2(c.Kinds):F3}" : $"{vb:F3}")} ビット/件(検証用)  親: {(chosen.Count == 0 ? "なし" : string.Join(" + ", chosen.Select(p => p.Name)))}");
        }
        Console.WriteLine($"  かかった時間 {sw.ElapsedMilliseconds} ms");
    }
    static double Bits(int[] y, int kinds, List<Parent> parents, int from, int n)
    {
        int size = 1; foreach (var p in parents) size *= p.Kinds; var t = new Cdf16[size]; Array.Fill(t, Cdf16.Uniform(kinds)); var c = new CostCoder();
        for (int i = from; i < from + n; i++) { int k = 0; foreach (var p in parents) k = k * p.Kinds + p.Values[i]; c.Symbol(y[i], ref t[k]); }
        return c.Bits;
    }

    /// <summary>検査値なしで、壊れた入力や切れた入力がどれだけ見逃されるか。</summary>
    public static void Damage()
    {
        var m = new ListContext<Order, OrderContext>(); var rnd = new Random(7);
        foreach (int n in new[] { 200, 10, 3, 1 })
        {
            int silent = 0, cuts = 0, cutSilent = 0;
            for (int t = 0; t < 20_000; t++) { if (t % 100 == 0) { good = ContextCoder.Encode(OrderData.Make(n, t + 1), m); plain = Show(ContextCoder.Decode(good, m)); } var b = (byte[])good.Clone(); b[rnd.Next(b.Length)] ^= (byte)(1 << rnd.Next(8)); if (Silent(b)) silent++; }
            for (int t = 0; t < 200; t++) { good = ContextCoder.Encode(OrderData.Make(n, t + 1), m); plain = Show(ContextCoder.Decode(good, m)); for (int k = 1; k <= Math.Min(20, good.Length); k++) { cuts++; if (Silent(good[..^k])) cutSilent++; } }
            Console.WriteLine($"  注文 {n,3} 件の塊(検査値なし): 1 ビット反転 2 万通り中 {silent} 通り({silent / 200.0:F1}%)、末尾を 1-20 バイト切った {cuts} 通り中 {cutSilent} 通りが、例外にならず別の値");
        }
        bool Silent(byte[] b) { try { return Show(ContextCoder.Decode(b, m)) != plain; } catch (InvalidDataException) { return false; } }
        var text = System.Text.Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(0, 100).Select(i => $"The order {i} was shipped on day {i * 7 % 31}. "))); int c = 0, cs = 0; for (int len = 20; len < 600; len++) { var x = LowLevel.Encode(text.AsSpan(0, len)); for (int k = 1; k <= 8; k++) { c++; try { if (!LowLevel.Decode(x.AsSpan(0, x.Length - k), len).AsSpan().SequenceEqual(text.AsSpan(0, len))) cs++; } catch (InvalidDataException) { } } } Console.WriteLine($"  5 章の例: 末尾を 1-8 バイト切った {c} 通り中 {cs} 通りが、例外にならず別の値");
    }
    static byte[] good = []; static string plain = "";
    static string Show(List<Order> l) => string.Join("|", l.Select(o => $"{o.Id},{o.TimeSeconds},{o.CustomerId},{o.Country},{o.Currency},{o.Sku},{o.UnitPrice},{o.Quantity},{o.Status},{o.Paid}"));

    /// <summary>辞書つき zstd と比べるために、同じ見本と評価データを書き出す。</summary>
    public static void Dump(string dir)
    {
        System.IO.Directory.CreateDirectory(dir); var all = OrderData.Make(20_000, 1);
        foreach (int n in new[] { 1, 10, 100, 1000 }) { File.WriteAllBytes($"{dir}/eval{n}.bin", MemoryPackSerializer.Serialize(all.GetRange(16_000, n))); using var w = new BinaryWriter(File.Create($"{dir}/train{n}.bin")); foreach (var chunk in all[..15_000].Chunk(n)) { var b = MemoryPackSerializer.Serialize(chunk.ToList()); w.Write(b.Length); w.Write(b); } }
    }
}
