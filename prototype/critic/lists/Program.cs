using System.Runtime.CompilerServices; using System.IO.Compression; using ContextEncDec;
string W = @"D:\CodexTemp\ContextEncDec\verify_relations\ex_" + args[0]; var T = System.Text.Json.JsonDocument.Parse(File.ReadAllText(W + ".schema.json")).RootElement;
using var f = new BinaryReader(File.OpenRead(W + ".values.bin")); var L = new List<(string, byte[][])>();
foreach (var t in T.EnumerateArray()) foreach (var c in t.GetProperty("cols").EnumerateArray())
{
    f.BaseStream.Seek(4L * f.ReadInt32(), SeekOrigin.Current); int n = f.ReadInt32(); if (n > 0) f.BaseStream.Seek(4L * n, SeekOrigin.Current);
    n = f.ReadInt32(); if (n > 0) { var w = new byte[n][]; for (int i = 0; i < n; i++) w[i] = f.ReadBytes(f.ReadInt32()); L.Add((t.GetProperty("name").GetString() + "." + c.GetProperty("name").GetString(), w)); }
}
string[] N = ["先頭省略", "+繰返し", "+2バイト文脈", "+両方"]; var sum = new long[N.Length + 1]; Console.WriteLine($"{args[0]}: 一覧 {L.Count}、値 {L.Sum(x => x.Item2.Length)}"); var sorted = 0;
foreach (var (name, w) in L.OrderByDescending(x => x.Item2.Sum(y => y.Length)))
{
    bool ok = true; for (int i = 1; i < w.Length; i++) ok &= w[i].AsSpan().SequenceCompareTo(w[i - 1]) > 0; if (ok) sorted++;
    var s = new long[N.Length]; for (int k = 0; k < N.Length; k++) { s[k] = Go([w], k); sum[k] += s[k]; }
    using var m = new MemoryStream(); using (var b = new BrotliStream(m, new BrotliCompressionOptions { Quality = 9 }, true)) foreach (var x in w) { b.Write(x); b.WriteByte(0); } sum[N.Length] += m.Length;
    if (w.Sum(x => x.Length) > 60000) Console.WriteLine($"  {name,-24}{w.Length,7}{w.Sum(x => x.Length),9}  " + string.Join(" ", s.Select((x, i) => N[i] + " " + x)) + " Brotli9 " + m.Length);
}
Console.WriteLine("合計 " + string.Join(" ", N.Select((x, i) => $"{x} {sum[i]}")) + $" Brotli9 {sum[^1]}  小さい順の一覧 {sorted}/{L.Count}");
var all = L.Select(x => x.Item2).ToArray(); for (int k = 0; k < N.Length; k++) Console.WriteLine($"1 つのモデルで全部の一覧を続ける: {N[k]} {Go(all, k)}");
static long Go(byte[][][] w, int k)
{
    var b = new Buf(); var e = new RangeEncoder<BufSink>(new BufSink(b)); var m = new Lister((k & 1) != 0, (k & 2) != 0); foreach (var x in w) m.Code(ref e, x); e.Finish(); var r = b.B[..b.N];
    var d = new RangeDecoder(r); var q = new Lister((k & 1) != 0, (k & 2) != 0);
    foreach (var x in w) { var y = new byte[x.Length][]; q.Code(ref d, y); for (int i = 0; i < y.Length; i++) if (!y[i].AsSpan().SequenceEqual(x[i])) throw new Exception("復号が違う"); }
    if (d.Finish() != r.Length) throw new Exception("長さが違う"); return r.Length;
}
sealed class Lister(bool rep, bool two)
{
    readonly IntM _n = new(), _a = new(), _b = new(); readonly Cdf16[] _hi = New(256), _lo = New(4096), _hi2 = New(two ? 65536 : 1), _lo2 = New(two ? 1 << 18 : 1); readonly BitModel[] _hit = Hits(); byte[] _past = new byte[1 << 16]; readonly int[] _at = new int[65536]; int _count = 1; CostCoder _z;
    static Cdf16[] New(int n) { var a = new Cdf16[n]; Array.Fill(a, Cdf16.Uniform()); return a; } static BitModel[] Hits() { var a = new BitModel[32]; Array.Fill(a, BitModel.Uniform); return a; }
    static int Seen(ref Cdf16 c) => Unsafe.Add(ref Unsafe.As<Cdf16, ushort>(ref c), 15);
    int Sym<TC>(ref TC c, int s, ref Cdf16 one, ref Cdf16 big) where TC : struct, IContextCoder, allows ref struct
    { if (Seen(ref big) >= 3) { s = c.Symbol(s, ref big); _z.Symbol(s, ref one); } else { s = c.Symbol(s, ref one); _z.Symbol(s, ref big); } return s; }
    int Byte<TC>(ref TC c, int v, int p, int pp) where TC : struct, IContextCoder, allows ref struct
    {
        if (!two) { int h = c.Symbol(v >> 4, ref _hi[p]); return h << 4 | c.Symbol(v & 15, ref _lo[p * 16 + h]); }
        int x = pp << 8 | p, g = Sym(ref c, v >> 4, ref _hi[p], ref _hi2[x]); return g << 4 | Sym(ref c, v & 15, ref _lo[p * 16 + g], ref _lo2[(uint)(x * 16 + g) * 2654435761u >> 14]);
    }
    public void Code<TC>(ref TC c, byte[][] w) where TC : struct, IContextCoder, allows ref struct
    {
        if ((int)_n.Code(ref c, (ulong)w.Length) != w.Length) throw new InvalidDataException(); byte[] last = [];
        for (int i = 0; i < w.Length; i++)
        {
            int same = TC.IsDecoding ? 0 : w[i].AsSpan().CommonPrefixLength(last); same = (int)_a.Code(ref c, (ulong)same); int rest = (int)_b.Code(ref c, TC.IsDecoding ? 0 : (ulong)(w[i].Length - same));
            var r = TC.IsDecoding ? new byte[same + rest] : w[i]; if (TC.IsDecoding) last.AsSpan(0, same).CopyTo(r); int p = same > 0 ? r[same - 1] : 0, pp = same > 1 ? r[same - 2] : 0, ptr = 0, run = 0; uint h = 0; for (int j = Math.Max(0, same - 4); j < same; j++) h = h << 8 | r[j];
            for (int j = same; j < r.Length; j++)
            {
                int b = r[j];
                if (rep)
                {
                    if (_count == _past.Length) Array.Resize(ref _past, _past.Length * 2); uint slot = h * 2654435761u >> 16; if (ptr == 0) { ptr = _at[slot]; run = 0; } _at[slot] = _count;
                    if (ptr != 0) { byte guess = _past[ptr]; if (c.Bit(b == guess ? 1 : 0, ref _hit[Math.Min(run, 31)]) != 0) { b = guess; ptr++; run++; } else { ptr = run = 0; b = Byte(ref c, b, p, pp); } } else b = Byte(ref c, b, p, pp);
                    _past[_count++] = (byte)b; h = h << 8 | (uint)b;
                }
                else b = Byte(ref c, b, p, pp);
                r[j] = (byte)b; pp = p; p = b;
            }
            last = w[i] = r;
        }
    }
}
