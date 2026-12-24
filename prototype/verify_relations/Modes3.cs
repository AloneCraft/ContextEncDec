using System.Diagnostics; using System.IO.Compression;
namespace ContextEncDec;
public static partial class Modes
{
    static readonly System.Collections.Concurrent.EnumerablePartitionerOptions OneByOne = System.Collections.Concurrent.EnumerablePartitionerOptions.NoBuffering;
    /// 書く順は標本で決める。その順で使える候補の上位 k 個と、単独の書き方を、全行で比べる
    static TablePlan[] Ordered(Db db, List<Cand>[][] c, int k, out int evals)
    {
        int n = 0; var plan = Orders(db, c); var o = plan.Select(p => new TablePlan { Order = p.Order, Plans = (Plan[])p.Plans.Clone() }).ToArray(); var jobs = db.Tables.SelectMany((t, i) => t.Cols.Select((_, x) => (t, i, x))).ToArray();
        Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(jobs, OneByOne), Search.Four, z =>
        {
            var (t, i, x) = z; uint done = 0; foreach (int y in plan[i].Order) { if (y == x) break; done |= 1u << y; } var single = c[i][x].Where(q => q.Alone).OrderBy(q => q.Bytes).Take(2); 
            var top = c[i][x].Where(q => !q.Alone && (q.Need & ~done) == 0).OrderBy(q => q.Bytes).Take(k); var list = single.Concat(top).Select(q => q.P.R == R.Last && q.P.B.Kind == 0 && Eval.Of(t, q.P.A) is { } v && Search.Strict(t.Cols[x], Eval.Dense(v)) ? q.P with { R = R.Strict } : q.P).ToArray(); Interlocked.Add(ref n, list.Length); o[i].Plans[x] = list.MinBy(p => ColumnCoder.Size(t, x, p));
        });
        evals = n; return o;
    }
    public static void Sample2(Db db)
    {
        var w = Stopwatch.StartNew(); var full = All(db); double fullTime = w.Elapsed.TotalSeconds; long best = Total(db, Orders(db, full)), alone = Total(db, [.. db.Tables.Select((t, i) => Search.Alone(t, full[i]))]);
        Console.WriteLine($"単独の最良 {alone:N0}、全行の総当たり {best:N0} バイト、{fullTime:F1} 秒"); string P(long b) => $"{b:N0} ({100.0 * (alone - b) / (alone - best):F1}%)";
        Console.WriteLine("A. 標本の大きさと取り方。得の割合は総当たりを 100% とする。順=標本で決めた順、k=全行で確かめる数");
        foreach (var (m, part) in new[] { (256, 256), (1024, 256), (4096, 1), (4096, 16), (4096, 256), (4096, 1024), (16384, 256) }) for (int seed = 1; seed <= 3; seed++)
        {
            var picks = db.Tables.ToDictionary(t => t, t => Pick(t, m, seed, part)); w.Restart(); var c = All(db, false, t => picks[t]); var p = Orders(db, c); double a = w.Elapsed.TotalSeconds; w.Restart(); var p1 = Ordered(db, c, 1, out int e1); double b1 = w.Elapsed.TotalSeconds; w.Restart(); var p3 = Ordered(db, c, 3, out int e3); double b3 = w.Elapsed.TotalSeconds;
            Console.WriteLine($"  標本 {m,6} 行(続き {part,4} 行) 種 {seed}: 標本だけ {P(Total(db, p))} {a:F1} 秒 / 順+k=1 {P(Total(db, p1))} +{b1:F1} 秒 {e1} 回 / 順+k=3 {P(Total(db, p3))} +{b3:F1} 秒 {e3} 回");
        }
        Console.WriteLine("B. 数式と実測。どちらも候補は「同じ行の列か親の列を文脈にした Ppm」だけにそろえた"); Func<Table, Src, bool> only = (_, s) => s.Kind is 1 or 2;
        List<Cand>[][] Ppm(List<Cand>[][] c) => [.. c.Select(t => t.Select(l => l.Where(q => q.Alone || q.P.R == R.Ppm && q.P.S < S.NarrowEven).ToList()).ToArray())]; long bestPpm = Total(db, Orders(db, Ppm(All(db, false, null, false, only))));
        string Q(long b) => $"{b:N0} ({100.0 * (alone - b) / (alone - bestPpm):F1}%)"; Console.WriteLine($"  全行: 実測 {Q(bestPpm)}、情報量だけ {Q(Total(db, Orders(db, ByEntropy(db, t => [.. Enumerable.Range(0, t.Rows)], false))))}、数式 {Q(Total(db, Orders(db, ByEntropy(db, t => [.. Enumerable.Range(0, t.Rows)], true))))}");
        foreach (int m in new[] { 1024, 4096, 16384 }) { var picks = db.Tables.ToDictionary(t => t, t => Pick(t, m, 1)); Console.WriteLine($"  標本 {m,6}: 実測 {Q(Total(db, Orders(db, Ppm(All(db, false, t => picks[t], false, only)))))}、情報量だけ {Q(Total(db, Orders(db, ByEntropy(db, t => picks[t], false))))}、数式 {Q(Total(db, Orders(db, ByEntropy(db, t => picks[t], true))))}"); }
        False(db);
    }
    /// 全部の相手を無関係にしたとき、標本がだまされる割合と、全行での損
    static void False(Db db)
    {
        Console.WriteLine("C. 相手の列をすべて行の間で混ぜた(本当の得は 0)。標本で一番よく見えた相手を選んだ結果。余裕 = 標本での得がこの割合を超えたときだけ採る");
        foreach (int m in new[] { 256, 1024, 4096, 16384 })
        {
            double[] margins = [0, 0.02, 0.05, 0.1]; var fooled = new int[4]; var delta = new long[4]; long alone = 0; int cols = 0, tries = 0; long[] worst = new long[4]; var gate = new object();
            var jobs = db.Tables.Where(t => t.Rows > m).SelectMany(t => t.Cols.Select((_, x) => (t, x))).ToArray();
            Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(jobs, OneByOne), Search.Four, z =>
            {
                var (t, x) = z; var rows = Pick(t, m, 1); var single = Search.Singles(t, x).Where(p => p.S is S.Freq or S.Runs or S.Int or S.Delta).Select(p => (p, b: ColumnCoder.Size(t, x, p, rows))).ToArray(); if (single.Length == 0) return; var s0 = single.MinBy(q => q.b); var lone = Search.AloneCosts(t, x, rows).MinBy(q => q.Bytes)!; long bestB = long.MaxValue; Plan bestP = default; int[]? bestC = null; int k = 0;
                foreach (var s in Search.Sources(t, x).Where(s => s.Kind is 1 or 2)) { var mixed = (int[])Eval.Of(t, s)!.Clone(); new Random(x * 1000 + s.A * 50 + s.B).Shuffle(mixed); var d = Eval.Dense(mixed); foreach (var r in new[] { R.Last, R.Split, R.Ppm }) { k++; var p = new Plan(r == R.Split && s0.p.S == S.Runs ? S.Freq : s0.p.S, r, s); long b = ColumnCoder.Size(t, x, p, rows, d); if (b < bestB) { bestB = b; bestP = p; bestC = d; } } }
                if (bestC is null) return; long f0 = ColumnCoder.Size(t, x, lone.P), f1 = ColumnCoder.Size(t, x, bestP, null, bestC);
                lock (gate) { cols++; tries += k; alone += f0; for (int i = 0; i < 4; i++) if (bestB < lone.Bytes * (1 - margins[i])) { fooled[i]++; delta[i] += f1 - f0; worst[i] = Math.Max(worst[i], f1 - f0); } }
            });
            Console.WriteLine($"  標本 {m,6}: 列 {cols}、試した組 {tries}。" + string.Join("  ", margins.Select((g, i) => $"余裕 {g:P0}: だまされた列 {fooled[i]}、全行の増減 {delta[i]:+#,0;-#,0;0} ({(double)delta[i] / alone:P2})、最悪 {worst[i]:+#,0;-#,0;0}")));
        }
    }
    public static void Ablate(Db db)
    {
        long lists = Whole.Lists(db); var c = All(db); TablePlan[] Best(Func<Cand, bool> f) => [.. db.Tables.Select((x, i) => Search.Order(x, [.. c[i].Select(z => z.Where(q => q.Alone || f(q)).ToList())]).plan)];
        long all = Real(db, Best(_ => true)) - lists; Console.WriteLine($"全部 {all:N0} バイト(一覧 {lists:N0} を除く、見出しを含む、復号で確認)"); void Show(string n, Func<Cand, bool> f) { long b = Real(db, Best(f)) - lists; Console.WriteLine($"  {n,-40} {b,11:N0}  増える {b - all,9:N0} ({(double)b / all - 1:P1})"); }
        Show("前の行・兄弟を使わない", q => q.P.A.Kind is not (3 or 4 or 5)); Show("同じ行の列を使わない", q => q.P.A.Kind != 1); Show("親の列を使わない", q => q.P.A.Kind != 2); Show("同じ行の列も親の列も使わない", q => q.P.A.Kind is not (1 or 2)); Show("差(Diff)を使わない", q => q.P.R != R.Diff); Show("同じ親の前の値との差(LastDiff)を使わない", q => q.P.R != R.LastDiff); Show("絞り込みを使わない", q => q.P.S < S.NarrowEven); Show("Diff と LastDiff だけ使う", q => q.P.R is R.None or R.Diff or R.LastDiff); Show("前の行・兄弟だけ使う", q => q.P.A.Kind is 0 or 3 or 4 or 5 && q.P.R != R.Diff && q.P.S < S.NarrowEven); Show("同じ行の列だけ使う", q => q.P.A.Kind is 0 or 1 && q.P.S < S.NarrowEven); Show("親の列だけ使う", q => q.P.A.Kind is 0 or 2 && q.P.S < S.NarrowEven);
        var best = Best(_ => true); long ma = 0, mb = 0; int masks = 0, tiny = 0; var kinds = new Dictionary<string, (int n, long gain)>(); int signs = 0, cols = 0;
        for (int i = 0; i < db.Tables.Count; i++) { var t = db.Tables[i]; var a = Search.Alone(t, c[i]); for (int x = 0; x < t.Cols.Count; x++) { long s = ColumnCoder.Size(t, x, a.Plans[x]), b = ColumnCoder.Size(t, x, best[i].Plans[x]); if (t.Cols[x].MaskOf >= 0) { masks++; ma += s; mb += b; if (b <= 16) tiny++; } else cols++; var p = best[i].Plans[x]; string k = p.A.Kind == 0 ? p.S >= S.NarrowEven ? "絞り込みだけ" : "単独" : p.R + " × " + (p.A.Kind switch { 1 => "同じ行", 2 => "親の列", 3 => "前の行", 4 => "前の兄弟", 5 => "兄弟の位置", 6 => "行番号", _ => "?" }); var o = kinds.GetValueOrDefault(k); kinds[k] = (o.n + 1, o.gain + s - b); if (p.R == R.Diff && p.Sign > 0) signs++; } }
        Console.WriteLine($"有無の印 {masks} 個: 単独 {ma:N0} → 関係 {mb:N0} バイト。16 バイト以下になった印 {tiny}"); Console.WriteLine("選ばれた関係(列の数、得のバイト): " + string.Join("、", kinds.OrderByDescending(k => k.Value.gain).Select(k => $"{k.Key} {k.Value.n} 列 {k.Value.gain:N0}")));
        var raw = new List<byte>(); foreach (var t in db.Tables) foreach (var x in t.Cols) { int w = x.V.Max() < 255 ? 1 : x.V.Max() < 65535 ? 2 : 4; foreach (int v in x.V) for (int k = 0; k < w; k++) raw.Add((byte)(v >> 8 * k)); } Console.WriteLine($"参考: 同じ番号の列を 1・2・4 バイトの整数で列ごとに並べ、Brotli 9 (窓 24) で {Brotli([.. raw]):N0} バイト(一覧を除く、元 {raw.Count:N0})");
    }
}
