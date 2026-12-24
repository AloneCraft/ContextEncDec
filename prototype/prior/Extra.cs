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
    private readonly FlagModel _sameDir; private readonly TextModel _dir, _name, _ext; private readonly IntModel _length, _time; private string _prevDir = ""; private long _prevTime; private int _prevExt;
    public FileContext() : this(false) { }
    protected FileContext(bool match) { _sameDir = Flag(); _dir = Text(1, match); _name = Text(1, match); _ext = Text(16); _length = Integer(16); _time = Integer(2); }
    protected override void OnReset() { _prevDir = ""; _prevTime = 0; _prevExt = 0; }
    public override FileEntry Code<TC>(ref TC c, FileEntry v)
    {
        bool same = _sameDir.Code(ref c, !TC.IsDecoding && v.Directory == _prevDir);
        string dir = same ? _prevDir : _dir.Code(ref c, v.Directory);
        string ext = _ext.Code(ref c, v.Extension, _prevExt);
        int e = 0; foreach (char ch in ext) e = e * 31 + ch; e &= 15;
        string name = _name.Code(ref c, v.Name);
        long len = (long)_length.Code(ref c, (ulong)v.Length, e);
        long time = _prevTime + _time.CodeSigned(ref c, v.Modified - _prevTime, same ? 1 : 0);
        _prevDir = dir; _prevTime = time; _prevExt = e;
        return TC.IsDecoding ? new FileEntry { Directory = dir, Name = name, Extension = ext, Length = len, Modified = time } : v;
    }
}
public sealed class FileMatch : FileContext { public FileMatch() : base(true) { } }

public static class Extra
{
    /// <summary>符号化 → 復号 → 再符号化が同じバイト列になるかを確かめる。</summary>
    public static bool VerifyRoundTripOnly<T>(T value, ContextModel<T> m) { try { var a = ContextCoder.Encode(value, m); var b = ContextCoder.Encode(ContextCoder.Decode(a, m), m); return a.AsSpan().SequenceEqual(b); } catch (InvalidDataException) { return false; } }
    /// <summary>符号化と復号で、使った文脈番号の並びまで同じかを確かめる。</summary>
    public static bool Verify<T>(T value, ContextModel<T> m) { try { m.Trace = []; var a = ContextCoder.Encode(value, m); var te = m.Trace; m.Trace = []; ContextCoder.Decode(a, m); return te.SequenceEqual(m.Trace); } catch (InvalidDataException) { return false; } finally { m.Trace = null; } }
    static byte[] Brotli(byte[] d, int q) { var o = new byte[BrotliEncoder.GetMaxCompressedLength(d.Length)]; BrotliEncoder.TryCompress(d, o, out int n, q, 24); return o[..n]; }
    public static void Hash() => Console.WriteLine($"{System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription} AVX2={System.Runtime.Intrinsics.X86.Avx2.IsSupported} V256={System.Runtime.Intrinsics.Vector256.IsHardwareAccelerated} 出力の指紋 {Convert.ToHexString(SHA256.HashData(ContextCoder.Encode(OrderData.Make(20000, 4), new ListContext<Order, OrderContext>())))[..16]}");
    public static void Run()
    {
        var o = OrderData.Make(50, 2);
        Console.WriteLine($"往復だけの検査: 正 {o.All(x => VerifyRoundTripOnly(x, new OrderContext()))} 誤 {o.All(x => VerifyRoundTripOnly(x, new WrongContext()))} | 文脈番号も比べる検査: 正 {o.All(x => Verify(x, new OrderContext()))} 誤 {o.All(x => Verify(x, new WrongContext()))}(false が検出)");
        var text = System.Text.Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("the quick brown fox jumps over the lazy dog. ", 40))); if (!LowLevel.Decode(LowLevel.Encode(text), text.Length).AsSpan().SequenceEqual(text)) throw new Exception("low"); Console.WriteLine($"低レベルの例: {text.Length} → {LowLevel.Encode(text).Length} B");
        // 実データ: SDK フォルダーのファイル一覧
        var files = new DirectoryInfo(@"C:\Program Files\dotnet").EnumerateFiles("*", SearchOption.AllDirectories).OrderBy(f => f.DirectoryName, StringComparer.Ordinal).ThenBy(f => f.Name, StringComparer.Ordinal).Where(f => f.FullName.All(ch => ch < 256))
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

    // ---- データからの文脈選び(適応符号長で採否を決める) ----
    public static void Select()
    {
        var data = OrderData.Make(20_000, 11);
        string[] names = ["顧客", "国", "通貨", "商品", "数量", "状態", "支払済"];
        Func<Order, int>[] get = [o => o.CustomerId, o => (int)o.Country, o => (int)o.Currency, o => o.Sku.GetHashCode(StringComparison.Ordinal) & 1023, o => Math.Min(o.Quantity, 15), o => (int)o.Status, o => o.Paid ? 1 : 0];
        var skuIds = data.Select(o => o.Sku).Distinct().Order(StringComparer.Ordinal).Select((s, i) => (s, i)).ToDictionary(x => x.s, x => x.i); get[3] = o => skuIds[o.Sku];
        // 人や AI が提案する派生候補。正しいもの 1 つと、もっともらしいが無関係なもの 2 つ。
        (string, int[])[] proposed = [("商品番号の先頭文字", data.Select(o => o.Sku[0] - 'A').ToArray()), ("曜日", data.Select(o => (int)(o.TimeSeconds / 86400 % 7)).ToArray()), ("時間帯", data.Select(o => (int)(o.TimeSeconds / 3600 % 24)).ToArray())];
        int[][] col = get.Select(g => data.Select(g).ToArray()).ToArray(); int rows = data.Count, F = names.Length; var sw = Stopwatch.StartNew();
        for (int f = 0; f < F; f++)
        {
            if (col[f].Max() > 15) { Console.WriteLine($"  {names[f],-4}: 種類が多いので整数/文字列モデル(この試作の選択対象外)"); continue; }
            var parents = new List<(string, int[])>(); double best = Bits(col[f], parents); double alone = best; var log = new List<string>();
            while (parents.Count < 3)
            {
                (string, int[]) pick = default; double b = best;
                for (int g = 0; g < F; g++)
                {
                    if (g < f) { var cand = (names[g], col[g]); if (parents.All(p => p.Item1 != cand.Item1)) { double x = Bits(col[f], [.. parents, cand]); if (x < b) { b = x; pick = cand; } } }
                    var prev = ($"前の{names[g]}", col[g].Prepend(0).Take(rows).ToArray()); if (parents.All(p => p.Item1 != prev.Item1)) { double x = Bits(col[f], [.. parents, prev]); if (x < b) { b = x; pick = prev; } }
                }
                if (f >= 4) foreach (var cand in proposed) if (parents.All(p => p.Item1 != cand.Item1)) { double x = Bits(col[f], [.. parents, cand]); if (x < b) { b = x; pick = cand; } }
                if (pick.Item2 is null || best - b < 0.01 * alone) break;          // 1% 以上縮まなければ採らない
                parents.Add(pick); log.Add($"+{pick.Item1} → {b / rows:F3}"); best = b;
            }
            Console.WriteLine($"  {names[f],-4}: 文脈なし {alone / rows:F3} bit/件 {string.Join("  ", log)}{(log.Count == 0 ? "  文脈を足しても縮まない" : "")}");
        }
        Console.WriteLine($"  選択にかかった時間 {sw.ElapsedMilliseconds} ms ({rows} 件, {F} 項目)");
    }
    /// <summary>復号側と同じ規則で学習しながら測った符号長。学習の遅さ(文脈の薄まり)が自動的に費用へ入る。</summary>
    static double Bits(int[] y, List<(string, int[])> parents)
    {
        int k = y.Max() + 1; var t = new Dictionary<long, double[]>(); double bits = 0;
        for (int i = 0; i < y.Length; i++) { long key = 0; foreach (var p in parents) key = key * 4099 + p.Item2[i]; if (!t.TryGetValue(key, out var c)) { t[key] = c = new double[k + 1]; Array.Fill(c, 0.4, 0, k); c[k] = 0.4 * k; } bits -= Math.Log2(c[y[i]] / c[k]); c[y[i]]++; c[k]++; }
        return bits;
    }
}
