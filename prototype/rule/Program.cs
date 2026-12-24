using ContextEncDec; using System.Numerics;
if (args[0] == "uni") { Uni(); return; }
List<Column> cols = args[0] switch { "load" => Data.Load(), "held" => Data.Held(), "big" => Data.Big(), _ => Mine.Get(args[0]).Item2 };
int[] ways = [1, 9, 3, 12, 14, 23, 17, 15, 7]; string[] est = ["実験式", "続けて学習・平均", "続けて学習・後半", "2回通す"]; int n = cols.Count; var all = new double[n][]; var es = new double[4][][]; for (int k = 0; k < 4; k++) es[k] = new double[n][];
Parallel.For(0, n, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
{
    var c = cols[i]; var f = Facts.Scan(c.V, false); var x = new ulong[c.V.Length]; for (int j = 0; j < x.Length; j++) x[j] = f.Norm(c.V[j]); var ch = Est.Chunks(x.Length); var e = Est.Extras(f, x, ch);
    all[i] = new double[ways.Length]; foreach (var z in es) { z[i] = new double[ways.Length]; Array.Fill(z[i], 1e300); }
    for (int q = 0; q < ways.Length; q++)
    {
        int w = ways[q]; all[i][q] = 1e300; if (!Make.Can(w, f, false)) continue; all[i][q] = Make.Encode(w, c.V, f, e, true).Bytes.Length;
        if (ch.Count == 1) { foreach (var z in es) z[i][q] = all[i][q]; continue; }      // 16,384 行以下は、全候補を書いて比べる
        es[0][i][q] = Est.Trial(w, f, e, x, ch, null) / 8; for (int k = 1; k < 4; k++) es[k][i][q] = Simple(w, f, e, x, ch, k) / 8;
    }
});
double best8 = 0, best9 = 0; for (int i = 0; i < n; i++) { best8 += all[i][..8].Min(); best9 += all[i].Min(); } int bigN = cols.Count(c => c.V.Length > 16384);
Console.WriteLine($"{args[0]}: {n} 列(16,384 行超は {bigN})。全候補を書いて復号で一致。最小の合計 8通り {best8:N0}、9通り {best9:N0}(8通りは +{best8 / best9 - 1:P3})");
for (int k = 0; k < 4; k++) foreach (int m in new[] { 8, 9 }) { double s = 0, worst = 0; int wi = 0, ok = 0; for (int i = 0; i < n; i++) { int p = 0; for (int q = 1; q < m; q++) if (es[k][i][q] < es[k][i][p]) p = q; s += all[i][p]; double r = all[i][p] / all[i].Min() - 1; if (r <= .01) ok++; if (r > worst && all[i][p] - all[i].Min() > 100) { worst = r; wi = i; } } Console.WriteLine($"  {est[k],-10} {m}通りから選ぶ: 9通りの最小より +{s / best9 - 1:P3}  1%以内 {ok}/{n}  最悪 +{worst:P1} {cols[wi].Name}"); }
static double Simple(int w, Facts f, Extra e, ulong[] x, List<(int From, int To)> ch, int kind)
{
    int rows = f.N; if (w is 1 or 9 or 12) return Est.Trial(w, f, e, x, ch, null);     // 計算だけで決まる分
    var m = Make.New(w, f.Keys.Length); m.N = rows; m.F = f; m.E = e; m.Reset(); var c = new CostCoder(); m.Head(ref c); double head = c.Bits; var got = new double[ch.Count]; int warm = 32; double seen = 0;
    double Go(ref CostCoder cc) { double t = 0; for (int k = 0; k < ch.Count; k++) { cc.Bits = 0; var (a, b) = ch[k]; for (int i = a; i < b; i++) { if (i == a + warm) cc.Bits = 0; m.Row(ref cc, x[i]); } got[k] = cc.Bits; t += cc.Bits; } return t; }
    int per = ch[0].To - ch[0].From - warm; seen = per * (double)ch.Count; double s1 = Go(ref c);
    if (kind == 1) return head + s1 / seen * rows;
    if (kind == 2) { double late = got.Skip(ch.Count / 2).Sum(), early = got.Take(ch.Count / 2).Sum(); return head + early + late / (seen / 2) * (rows - seen / 2); }
    double s2 = Go(ref c); return head + Math.Max(0, s1 - s2) + s2 / seen * rows;
}
static void Uni()
{
    var g = new Random(4); double worst = 0; uint wn = 0; int cases = 0;
    var ns = new List<uint> { 1, 2, 3, 65535, 65536, 65537, 70000, 200000, 1000000, (1u << 24) - 1, 1u << 24, (1u << 24) + 1, 1000000000, (1u << 30) + 1, int.MaxValue }; for (int i = 0; i < 60; i++) ns.Add((uint)Math.Pow(2, 1 + 29.9 * g.NextDouble()));
    foreach (uint n in ns) { var v = new int[40000]; for (int i = 0; i < v.Length; i++) v[i] = i < 4 ? (i % 2 == 0 ? 0 : (int)(n - 1)) : (int)g.NextInt64(n); var m = new U(n, v); var b = ContextCoder.Encode(0, m); ContextCoder.Decode(b, m); cases++; double loss = (b.Length - 8) * 8.0 / v.Length - Math.Log2(n) - m.Other(v.Length); if (n > 2 && loss > worst) { worst = loss; wn = n; } }
    Console.WriteLine($"1回で割る Uniform: {cases} 通りの範囲で往復が一致。理想との差は最大 {worst:F4} ビット/件(範囲 {wn:N0})");
}
sealed class U(uint n, int[] v) : ContextModel<int>
{
    public double Other(int rows) => 2.0 * (rows / 7 + 1) / rows * 1.5;     // 間に混ぜた 3 種類の記号の分
    public override int Code<TC>(ref TC c, int _) { for (int i = 0; i < v.Length; i++) { if (i % 7 == 0) c.Uniform((uint)(i % 8), 8); uint y = c.Uniform(TC.IsDecoding ? 0 : (uint)v[i], n); if (TC.IsDecoding && y != v[i]) throw new Exception("復号が違う"); } return 0; }
}
