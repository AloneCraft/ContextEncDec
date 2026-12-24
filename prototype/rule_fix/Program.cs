using ContextEncDec;
if (args.Length > 0) { Fk.Run(args[0]); return; }
int[] ways = [1, 9, 3, 12, 14, 23, 17, 15, 7]; var g = new Random(6); int trips = 0, thrown = 0, silent = 0; var other = new Dictionary<string, int>();
long[] Mk(int n, Func<int, long> f) => [.. Enumerable.Range(0, n).Select(f)];
var sets = new List<long[]> { new long[] { 0 }, new long[] { long.MinValue }, new long[] { long.MaxValue, long.MinValue }, new long[] { 5, 5, 5 }, new long[] { -1, 0, 1 }, Mk(300, _ => 7), Mk(1000, i => i * 60), Mk(1000, i => long.MaxValue - i * 3L), Mk(3000, _ => g.Next(40)), Mk(3000, i => i / 7 % 90), Mk(3000, _ => g.NextInt64(long.MinValue, long.MaxValue)), Mk(3000, i => (i * 37) % 200), Mk(2000, i => g.Next(50) == 0 ? g.Next(1 << 30) : i * 4L), Mk(1025, i => i % 2 == 0 ? long.MinValue : long.MaxValue), new long[] { long.MinValue, 0 }, new long[] { 0, long.MinValue }, new long[] { -(1L << 62), 1L << 62 }, Mk(1000, i => i % 3 == 0 ? long.MinValue : i % 3 == 1 ? 0 : i), Mk(1000, i => (i & 1) == 0 ? -(1L << 62) : 1L << 62), Mk(1000, i => unchecked((long)((ulong)g.NextInt64() * 2 ^ 1UL << 63))), Mk(900, i => i < 256 ? i : g.Next(256)), Mk(900, i => i < 257 ? i : g.Next(257)) };
for (int bits = 60; bits < 64; bits++) foreach (long off in new long[] { -1, 0, 1 }) { ulong w0 = (1UL << bits) + (ulong)off; sets.Add([long.MinValue, unchecked((long)((1UL << 63) + w0)), long.MinValue, unchecked((long)((1UL << 63) + w0 / 2))]); }
var watch = System.Diagnostics.Stopwatch.StartNew(); double slow = 0;
foreach (var v in sets)
{
    var f = Facts.Scan(v, false); var x = v.Select(f.Norm).ToArray(); var e = Est.Extras(f, x, Est.Chunks(x.Length));
    foreach (int w in ways)
    {
        if (!Make.Can(w, f, false)) continue; byte[] b = Make.Encode(w, v, f, e, true).Bytes; trips++;
        for (int t = 0; t < 150; t++)
        {
            var y = b.ToArray(); y[g.Next(y.Length)] ^= (byte)(1 << g.Next(8)); if (t % 5 == 0) y = y[..g.Next(y.Length)];
            var d = Make.New(w, w == 15 ? 256 : 65536); d.N = v.Length; double at = watch.Elapsed.TotalSeconds;
            try { ContextCoder.Decode(y, d); silent++; } catch (InvalidDataException) { thrown++; } catch (Exception ex) { string k = Make.Names[w] + ": " + ex.GetType().Name; other[k] = other.GetValueOrDefault(k) + 1; }
            slow = Math.Max(slow, watch.Elapsed.TotalSeconds - at);
        }
    }
}
Console.WriteLine($"往復 {trips} 通り合格。壊した入力: 不正と判定 {thrown}、気づかない {silent}、想定外の例外 {other.Values.Sum()}({string.Join("、", other.Select(p => p.Key + " " + p.Value))})。1件の最長 {slow:F3} 秒");

sealed class U(uint n, int[] v) : ContextModel<int> { public override int Code<TC>(ref TC c, int _) { foreach (int x in v) { uint y = c.Uniform(TC.IsDecoding ? 0 : (uint)x, n); if (TC.IsDecoding && y != x) throw new Exception("復号が違う"); } return 0; } }

static class Fk
{
    static readonly int[] W = [1, 9, 3, 7, 12, 14, 23, 17, 15];
    public static void Run(string set)
    {
        string b = @"D:\CodexTemp\ContextEncDec\verify_relations\ex_" + set; using var f = new BinaryReader(File.OpenRead(b + ".values.bin")); var l = new List<(string, long[])>();
        int[] Ints() { int n = f.ReadInt32(); if (n < 0) return []; var a = new int[n]; Buffer.BlockCopy(f.ReadBytes(4 * n), 0, a, 0, 4 * n); return a; }
        foreach (var t in System.Text.Json.JsonDocument.Parse(File.ReadAllText(b + ".schema.json")).RootElement.EnumerateArray())
        {
            var cols = t.GetProperty("cols").EnumerateArray().ToArray(); var v = new int[cols.Length][]; var num = new int[cols.Length][];
            for (int i = 0; i < cols.Length; i++) { v[i] = Ints(); num[i] = Ints(); int n = f.ReadInt32(); for (int j = 0; j < n; j++) f.BaseStream.Seek(f.ReadInt32(), SeekOrigin.Current); }
            for (int i = 0; i < cols.Length; i++) { if (cols[i].GetProperty("fk").ValueKind == System.Text.Json.JsonValueKind.Null) continue; int m = cols[i].GetProperty("mask").GetInt32(); var x = v[i].Select(z => (long)(num[i].Length > 0 ? num[i][z] : z)); if (m >= 0) x = x.Where((_, j) => v[m][j] == Present(v[i], v[m])); l.Add((t.GetProperty("name").GetString() + "." + cols[i].GetProperty("name").GetString(), [.. x])); }
        }
        l = [.. l.Where(x => x.Item2.Length > 0)]; long bs = 0, ps = 0; int ok = 0, big = 0; double worst = 0; string wn = ""; var won = new int[W.Length]; var gate = new object();
        Parallel.ForEach(l, new ParallelOptions { MaxDegreeOfParallelism = 4 }, z =>
        {
            var (name, a) = z; var q = Facts.Scan(a, false); var x = a.Select(q.Norm).ToArray(); var ch = Est.Chunks(x.Length); var e = Est.Extras(q, x, ch); var s = new long[W.Length]; var g = new double[W.Length];
            for (int i = 0; i < W.Length; i++) { s[i] = long.MaxValue; g[i] = 1e300; if (!Make.Can(W[i], q, false)) continue; s[i] = Make.Encode(W[i], a, q, e, true).Bytes.Length; g[i] = ch.Count == 1 ? s[i] : Simple(W[i], q, e, x, ch); }
            int p = 0; for (int i = 1; i < W.Length; i++) if (g[i] < g[p]) p = i; long best = s.Min();
            lock (gate) { bs += best; ps += s[p]; won[Array.IndexOf(s, best)]++; if (ch.Count > 1) big++; double r = (double)s[p] / best - 1; if (r <= .01) ok++; if (r > worst && s[p] - best > 100) { worst = r; wn = name; } }
        });
        Console.WriteLine($"{set}: FK {l.Count} cols, over16384 {big}, best {bs}, picked {ps} (+{(double)ps / bs - 1:P3}), within1% {ok}, worst +{worst:P1} {wn}, wins 1..9 {string.Join(' ', won)}");
    }
    static int Present(int[] v, int[] m) => 1;
    static double Simple(int w, Facts f, Extra e, ulong[] x, List<(int From, int To)> ch)
    {
        if (w is 1 or 9 or 12) return Est.Trial(w, f, e, x, ch, null) / 8; var m = Make.New(w, f.Keys.Length); m.N = f.N; m.F = f; m.E = e; m.Reset(); var c = new CostCoder(); m.Head(ref c); double head = c.Bits, t = 0, seen = 0;
        foreach (var (a, b) in ch) { c.Bits = 0; for (int i = a; i < b; i++) { if (i == a + 32) c.Bits = 0; m.Row(ref c, x[i]); } t += c.Bits; seen += b - a - 32; } return (head + t / seen * f.N) / 8;
    }
}
