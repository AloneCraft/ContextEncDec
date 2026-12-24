using System.Diagnostics; using System.IO.Compression;
namespace ContextEncDec;
public static partial class Modes
{
    public static List<Cand>[][] All(Db db, bool pairs = false, Func<Table, int[]?>? rows = null, bool narrow = true, Func<Table, Src, bool>? allow = null)
    {
        var o = db.Tables.Select(t => new List<Cand>[t.Cols.Count]).ToArray(); var jobs = db.Tables.SelectMany((t, i) => t.Cols.Select((_, x) => (t, i, x))).OrderByDescending(z => z.t.Rows).ToArray();
        Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(jobs, System.Collections.Concurrent.EnumerablePartitionerOptions.NoBuffering), Search.Four, z => { var r = rows?.Invoke(z.t); var c = Search.Column(z.t, z.x, allow is null ? null : s => allow(z.t, s), r, narrow); o[z.i][z.x] = Search.Polish(z.t, z.x, c, pairs, r); });
        return o;
    }
    public static long Real(Db db, TablePlan[] p) { var b = Whole.Encode(db, p); Whole.Check(b, db); return b.Length; }
    static int Brotli(byte[] d) { var o = new byte[BrotliEncoder.GetMaxCompressedLength(d.Length)]; if (!BrotliEncoder.TryCompress(d, o, out int n, 9, 24)) throw new Exception(); return n; }

    /// 使う関係を 1 つずつ増やし、DB 全体を書いて、戻ることを確かめた大きさ
    public static void Sizes(Db db)
    {
        long lists = Whole.Lists(db); Console.WriteLine($"値の一覧(どの方法でも同じ) {lists:N0} バイト。以下の大きさは見出しを含み、一覧を除く。全部、復号で確認した");
        var t = Stopwatch.StartNew(); var c = All(db); Console.WriteLine($"  全候補の総当たり {t.Elapsed.TotalSeconds:F1} 秒、候補 {c.Sum(z => z.Sum(q => q.Count)):N0}");
        TablePlan[] Best(Func<Cand, bool> f, Func<Table, List<Cand>[], (TablePlan, long)> order) => [.. db.Tables.Select((x, i) => order(x, [.. c[i].Select(z => z.Where(q => q.Alone || f(q)).ToList())]).Item1)];
        void Show(string n, TablePlan[] p) { long b = Real(db, p); Console.WriteLine($"  {n,-46} {b - lists,11:N0}  一覧込み {b,11:N0}"); }
        Show("すべて Frequent か Int", [.. db.Tables.Select((x, i) => new TablePlan { Order = [.. Enumerable.Range(0, x.Cols.Count)], Plans = [.. x.Cols.Select((k, j) => c[i][j].FirstOrDefault(q => q.P.R == R.None && q.P.S == (k.Domain > 0 ? S.Freq : S.Int))?.P ?? c[i][j][0].P)] })]);
        Show("列ごとに最良の単独の書き方", [.. db.Tables.Select((x, i) => Search.Alone(x, c[i]))]);
        static bool Self(Src s) => s.Kind is 0 or 3 or 4 or 5; bool Par(Src s) => s.Kind == 2;
        Show("+候補の絞り込み", Best(q => q.P.R == R.None || q.P.A.Kind == 0, Search.Order)); Show("+前の行・兄弟", Best(q => q.P.R != R.Diff && Self(q.P.A), Search.Order)); Show("+同じ行の列(絞り込みと兄弟も)", Best(q => q.P.R != R.Diff && !Par(q.P.A), Search.Order));
        Show("+親の列", Best(q => q.P.R != R.Diff, Search.Order)); Show("+列どうしの差(=全部、順は最良)", Best(_ => true, Search.Order));
        Show("全部、宣言の順", Best(_ => true, Search.Declared)); Show("全部、得の大きい組から", Best(_ => true, Search.Greedy)); Show("全部、ただし絞り込みなし", Best(q => q.P.S < S.NarrowEven, Search.Order));
        Show("全部、ただし Ppm なし", Best(q => q.P.R != R.Ppm, Search.Order)); Show("全部、ただし Split なし", Best(q => q.P.R != R.Split, Search.Order)); Show("全部、ただし Last なし", Best(q => q.P.R != R.Last, Search.Order)); Show("全部、ただし Strict なし", Best(q => q.P.R != R.Strict, Search.Order)); Show("関係は Ppm だけ", Best(q => q.P.R is R.None or R.Ppm, Search.Order));
        t.Restart(); c = All(db, true); Show("全部+文脈 2 列まで", Best(_ => true, Search.Order)); Console.WriteLine($"  2 列の総当たり {t.Elapsed.TotalSeconds:F1} 秒");
        var best = Best(_ => true, Search.Order); Console.WriteLine("列ごと: 行数、単独の最良(バイト)、関係を使った最良、選んだ書き方");
        for (int i = 0; i < db.Tables.Count; i++) { var x = db.Tables[i]; Console.WriteLine($" [{x.Name}] {x.Rows:N0} 行、順 {string.Join(",", best[i].Order.Select(o => x.Cols[o].Name))}"); for (int j = 0; j < x.Cols.Count; j++) { var a = Search.Alone(x, c[i]).Plans[j]; long s = ColumnCoder.Size(x, j, a), b = ColumnCoder.Size(x, j, best[i].Plans[j]); Console.WriteLine($"   {x.Cols[j].Name,-12} {s,9:N0} {a.S,-6} -> {b,9:N0}  {best[i].Plans[j].Text(x, j)}"); } }
    }
}
