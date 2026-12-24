using System.Diagnostics; using System.IO.Compression; using System.Numerics; using ContextEncDec;
public static class Make
{
    public static readonly string[] Names = ["整数そのまま", "定数", "等差", "整数", "整数+前のけた", "差", "差(仕様の符号つき)", "差+前のけた", "差の差", "範囲で公平", "一覧+公平", "一覧+固定の表", "一覧+減らす", "一覧+Frequent", "一覧+Runs", "一覧+直前の値", "よく出る値だけ一覧", "よく出る差だけ一覧", "外れ値を分ける", "塊1024の範囲", "塊128の範囲", "塊ごとに選ぶ", "塊ごとに選ぶ(一覧つき)", "一覧+続きの予想"];
    public static Way New(int w, int k, long step = 0) => w switch { 0 => new IntRaw(), 1 => new Const(), 2 => new Arith { Step = step }, 3 => new IntCtx(false), 4 => new IntCtx(true), 5 => new Delta(0), 6 => new Delta(1), 7 => new Delta(2), 8 => new Delta2(), 9 => new Whole(), >= 10 and <= 15 => new Listed(w - 10, k), 16 => new ListedEsc(), 17 => new DeltaEsc(), 18 => new Outlier(), 19 => new BlockRange(1024), 20 => new BlockRange(128), 21 => new Mixed(k, false), 22 => new Mixed(k, true), _ => new Follow() };
    public static bool Can(int w, Facts f, bool arith) => w switch { 1 => f.R == 0, 2 => arith, 10 or 11 or 12 => !f.Overflow, 13 or 14 or 22 or 23 => !f.Overflow && f.Keys.Length <= 65536, 15 => !f.Overflow && f.Keys.Length <= 256, _ => true };
    public static (byte[] Bytes, Way Way) Encode(int w, long[] v, Facts f, Extra e, bool check)
    {
        long step = v.Length > 1 ? (long)((ulong)(v[1] - v[0]) / 1) : 0; step = f.G != 0 ? step / (long)f.G : 0;
        var m = New(w, f.Keys.Length, step); m.N = v.Length; m.F = f; m.E = e; if (m is Mixed x) x.Plan(m.Prepare(v)); var b = ContextCoder.Encode(v, m);
        if (check) { var d = New(w, w is 15 or 22 ? f.Keys.Length : w is 13 or 14 ? 65536 : 2); d.N = v.Length; if (!ContextCoder.Decode(b, d).AsSpan().SequenceEqual(v)) throw new Exception("元に戻らない: " + Names[w]); }
        return (b, m);
    }
    public static bool IsArith(long[] v) { for (int i = 2; i < v.Length; i++) if (v[i] - v[i - 1] != v[1] - v[0]) return false; return v.Length > 1; }
}
public static class Est
{
    public const int Chunk = 1024; public static int Count = 16, Long = 1024;
    public static List<(int From, int To)> Chunks(int n) { if (n <= Long * Count) return [(0, n)]; var l = new List<(int, int)>(); for (int i = 0; i < Count; i++) { int s = (int)((long)i * (n - Long) / (Count - 1)); l.Add((s, s + Long)); } return l; }
    /// 順序を見て決める一覧。x は並んだ後の行の塊だけ
    public static Extra Extras(Facts f, ulong[] x, List<(int From, int To)> ch)
    {
        var e = new Extra(); int m = f.Sample.Length; double logR = Math.Log2(f.R + 1.0);
        double IntBits(IEnumerable<ulong> s) { var h = new Dictionary<int, int>(); long raw = 0; int n = 0; foreach (ulong y in s) { int b = 64 - BitOperations.LeadingZeroCount(y); h[b] = h.GetValueOrDefault(b) + 1; raw += Math.Max(0, b - 1); n++; } return n == 0 ? 0 : raw / (double)n + h.Values.Sum(c => c * Math.Log2((double)n / c)) / n; }
        double esc = Math.Min(logR, IntBits(f.Sample)); int total = f.Counts.Sum();
        e.Frequent = [.. f.Keys.Where((_, i) => f.Counts[i] * (esc - Math.Log2((double)f.N / f.Counts[i])) > 25 + Math.Max(0, logR - Math.Log2(f.Keys.Length + 1.0))).Take(65535)];
        var set = e.Frequent.ToHashSet(); var rest = f.Sample.Where(y => !set.Contains(y)).ToArray(); e.EscUniform = rest.Length > 0 && IntBits(rest) >= logR;
        var o = f.Sample.Order().ToArray(); double best = 1e300; double[] qs = [0, .001, .003, .01, .03, .1];
        foreach (double a in qs) foreach (double b in qs) { int i = (int)(a * m), j = m - 1 - (int)(b * m); if (j < i) continue; ulong lo = a == 0 ? 0 : o[i], hi = b == 0 ? f.R : o[j]; int outs = o.Count(y => y < lo || y > hi); double q = (double)outs / m, cost = (q is 0 or 1 ? 0 : -q * Math.Log2(q) - (1 - q) * Math.Log2(1 - q)) + (1 - q) * Math.Log2(hi - lo + 1.0) + q * (3 + IntBits(o.Where(y => y < lo || y > hi))); if (cost < best) { best = cost; e.Lo = lo; e.Hi = hi; } }
        var d = new Dictionary<long, int>(); int seen = 0; foreach (var (s, t) in ch) for (int i = s + 1; i < t; i++) { long y = (long)(x[i] - x[i - 1]); d[y] = d.GetValueOrDefault(y) + 1; seen++; }
        double scale = seen == 0 ? 1 : (f.N - 1.0) / seen; e.Deltas = [.. d.Where(p => p.Value >= 2 && p.Value * scale * (Math.Log2(Math.Abs((double)p.Key) + 1.0) + 2 - Math.Log2((double)seen / p.Value)) > 30 + Math.Log2(Math.Abs((double)p.Key) + 1.0)).Select(p => p.Key).Order().Take(65535)];
        return e;
    }
    /// 試し書き。ordered なら並んだ塊、そうでなければ無作為標本(順序に頼らない書き方だけに意味がある)
    public static double Trial(int w, Facts f, Extra e, ulong[] x, List<(int From, int To)> ch, long[]? v)
    {
        int n = f.N; double logR = Math.Log2(f.R + 1.0);
        var m = Make.New(w, f.Keys.Length); m.N = n; m.F = f; m.E = e; m.Reset(); var c = new CostCoder();
        if (w == 1) { m.Head(ref c); return c.Bits; } if (w == 2) { m.Head(ref c); return c.Bits + 40; }
        m.Head(ref c); double head = c.Bits; c.Bits = 0;
        if (w == 9) return head + n * logR; if (w == 10) return head + n * Math.Log2(f.Keys.Length);
        if (w is 11 or 12) { double s = 0; if (w == 11) foreach (int k in f.Counts) s += k * Math.Log2((double)n / k); else { s = LogFact(n); foreach (int k in f.Counts) if (k > 1) s -= LogFact(k); } return head + s; }
        bool whole = ch.Count == 1 && ch[0].To == n && x.Length == n; double learn = 0;
        if (m is Mixed) return double.PositiveInfinity;                                  // 見積りの対象にしない
        bool primed = !whole && w is 13 or 14 or 23 && !whole; var buf = new ulong[x.Length];
        if (primed)
        {
            double miss = 1; if (w == 14) { int mv = 0, q = 0; foreach (var (s, t) in ch) for (int i = s + 1; i < t; i++) { q++; int a = f.Index(x[i]), b = f.Index(x[i - 1]); if (a != b && a != b + 1) mv++; } miss = (double)mv / q; }
            learn = m is Listed li ? li.Prime(miss) : ((Follow)m).Prime(1);
        }
        (double, int) Pass(ref CostCoder cc)
        {
            double sum = 0; int rows = 0;
            foreach (var (s, t) in ch)
            {
                int len = t - s, warm = whole || w is 19 or 20 ? 0 : 32; Array.Copy(x, s, buf, 0, len); cc.Bits = 0;
                if (w is 19 or 20) for (int a = 0; a < len; a += Chunk) m.Block(ref cc, buf, a, Math.Min(len, a + Chunk));
                else for (int i = 0; i < len; i++) { if (i == warm) cc.Bits = 0; m.Row(ref cc, buf[i]); }
                sum += cc.Bits; rows += len - warm;
            }
            return (sum, rows);
        }
        var (s1, r1) = Pass(ref c); if (whole) return head + s1; if (primed) return head + learn + s1 / r1 * n;
        var (s2, r2) = Pass(ref c); return head + Math.Max(0, s1 - s2) + s2 / r2 * n;
    }
    public static double LogFact(long n) { double x = n + 1; return n < 2 ? 0 : ((x - 0.5) * Math.Log(x) - x + 0.5 * Math.Log(2 * Math.PI) + 1 / (12 * x)) / Math.Log(2); }
    public static void Calibrate()
    {
        var g = new Random(2); foreach (int v in new[] { 1, 2, 4, 8, 16, 31, 64, 200, 1000 })
        {
            double a = 0, b = 0, h = 0; int T = 40000; for (int t = 0; t < T; t++) { double p = g.NextDouble(); var m = BitModel.Uniform; var q = new BitModel { P0 = (ushort)Math.Clamp((int)(p * 65536), 64, 65472), N = 31 }; var c = new CostCoder(); var d = new CostCoder(); for (int i = 0; i < v; i++) { int bit = g.NextDouble() < p ? 0 : 1; c.Bit(bit, ref m); d.Bit(bit, ref q); h -= Math.Log2(bit == 0 ? p : 1 - p); } a += c.Bits; b += d.Bits; }
            Console.WriteLine($"{v,5} 回: 学習の費用 {(a - b) / T:F3}  慣れた後の無駄/回 {(b - h) / T / v:F4}");
        }
    }
}
public static class Run { public static string Tag = "x"; }
