using System.Diagnostics;
namespace ContextEncDec;
public static partial class Modes
{
    public static void Verify(Db db)
    {
        long lists = Whole.Lists(db); var c = All(db, true); int n = 0; var by = new System.Collections.Concurrent.ConcurrentDictionary<string, int>(); var jobs = db.Tables.SelectMany((t, i) => t.Cols.Select((_, x) => (t, i, x))).OrderByDescending(z => z.t.Rows).ToArray();
        Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(jobs, OneByOne), Search.Four, z =>
        {
            foreach (var q in c[z.i][z.x]) { var b = new Buf(); var e = new RangeEncoder<BufSink>(new BufSink(b)); new ColumnCoder(z.t, z.x, q.P).Code(ref e); e.Finish(); if (b.N != q.Bytes) throw new Exception("測った大きさと実物が違う"); var u = With(z.t, z.x); var d = new RangeDecoder(b.B.AsSpan(0, b.N)); new ColumnCoder(u, z.x, q.P).Code(ref d); if (!u.Cols[z.x].V.AsSpan().SequenceEqual(z.t.Cols[z.x].V)) throw new Exception("復号が違う " + q.P.Text(z.t, z.x)); Interlocked.Increment(ref n); by.AddOrUpdate(q.P.S + "/" + q.P.R, 1, (_, k) => k + 1); }
        });
        Console.WriteLine($"全候補 {n:N0} を 1 つずつ書いて復号し、元と同じことと、測った大きさが実物と同じことを確認。書き方の組: " + string.Join("、", by.OrderBy(k => k.Key).Select(k => k.Key + " " + k.Value)));
        var one = c.Select((t, i) => t.Select(l => l.Where(q => q.P.B.Kind == 0).ToList()).ToArray()).ToArray(); var alone = db.Tables.Select((t, i) => Search.Alone(t, c[i])).ToArray(); var best1 = Orders(db, one); var best2 = Orders(db, c); long a = Real(db, alone) - lists, r1 = Real(db, best1) - lists, r2 = Real(db, best2) - lists; Console.WriteLine($"実物(一覧を除く): 単独 {a:N0}、文脈 1 列 {r1:N0}、文脈 2 列まで {r2:N0}");
        for (int seed = 1; seed <= 3; seed++) foreach (int m in new[] { 4096, 16384 })
        {
            var picks = db.Tables.ToDictionary(t => t, t => Pick(t, m, seed)); var w = Stopwatch.StartNew(); var s1 = All(db, false, t => picks[t]); var p1 = Ordered(db, s1, 3, out _); double t1 = w.Elapsed.TotalSeconds; w.Restart(); var s2 = All(db, true, t => picks[t]); var raw = Orders(db, s2); var p2 = Ordered(db, s2, 3, out _); double t2 = w.Elapsed.TotalSeconds;
            long x1 = Real(db, p1) - lists, x0 = Real(db, raw) - lists, x2 = Real(db, p2) - lists; Console.WriteLine($"  すすめる手順 標本 {m:N0}・種 {seed}・順は標本・上位 3 個と単独を全行で確認: 1 列 {x1:N0} (1 列の総当たりの得の {100.0 * (a - x1) / (a - r1):F1}%、{t1:F1} 秒)、2 列まで {x2:N0} (2 列の総当たりの得の {100.0 * (a - x2) / (a - r2):F1}%、{t2:F1} 秒)、2 列まで・確認なし {x0:N0} ({100.0 * (a - x0) / (a - r2):F1}%)");
        }
        long rows = db.Tables.Sum(t => (long)t.Rows), cells = db.Tables.Sum(t => (long)t.Rows * t.Cols.Count(q => q.MaskOf < 0)); foreach (var (name, p) in new[] { ("単独", alone), ("文脈 1 列", best1), ("文脈 2 列まで", best2) }) { double e = 1e9, d = 1e9; for (int i = 0; i < 3; i++) { var w = Stopwatch.StartNew(); var b = Whole.Encode(db, p); e = Math.Min(e, w.Elapsed.TotalNanoseconds / cells); w.Restart(); Whole.Check(b, db); d = Math.Min(d, w.Elapsed.TotalNanoseconds / cells); } Console.WriteLine($"  時間(1 スレッド、3 回の最短、1 値あたり。準備と一覧を含む参考値) {name}: 書く {e:F0} ns、読んで比べる {d:F0} ns"); }
        long most = 0, sum = 0; string which = ""; for (int i = 0; i < db.Tables.Count; i++) { var t = db.Tables[i]; for (int x = 0; x < t.Cols.Count; x++) { var p = best1[i].Plans[x]; if (p.R != R.Ppm || p.A.Kind is 0) continue; var v = Eval.Of(t, p.A) ?? [.. Enumerable.Range(0, t.Rows).Select(r => r == 0 ? -3 : p.A.Kind == 4 && t.Cols[t.Group].V[r] != t.Cols[t.Group].V[r - 1] ? -2 : t.Cols[x].V[r - 1])]; int k = Count(t.Cols[x].V, v, null).pairs; sum += k; if (k > most) { most = k; which = t.Name + "." + t.Cols[x].Name; } } } Console.WriteLine($"  Ppm が覚える(文脈、値)の組: 合計 {sum:N0}、最大の列 {which} {most:N0}");
    }
}
