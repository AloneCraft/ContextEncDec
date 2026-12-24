using System.Numerics; using System.Runtime.InteropServices;
namespace ContextEncDec;

public sealed record Cand(Plan P, uint Need, long Bytes) { public bool Alone => P.A.Kind == 0 && P.S < S.NarrowEven; }
public static class Search
{
    public static readonly ParallelOptions Four = new() { MaxDegreeOfParallelism = 4 };
    // ---- 数の列に、値の一覧を使うかを決める ----
    public static void Normalize(Db d)
    {
        var all = d.Tables.SelectMany(t => t.Cols.Select((c, i) => (t, c, i))).Where(z => z.c.Fk is null && z.c.K == 0).ToArray();
        Parallel.ForEach(all, Four, z =>
        {
            var (t, c, i) = z; long raw = Singles(t, i).Min(p => ColumnCoder.Size(t, i, p)); var v = c.V; var u = v.Where(x => x >= 0).Distinct().Order().ToArray(); if (u.Length == 0) { c.K = 1; c.Numbers = [0]; return; }
            var at = u.Select((x, k) => (x, k)).ToDictionary(x => x.x, x => x.k); var tmp = new Table { Name = t.Name, Rows = t.Rows, Group = t.Group, Cols = [.. t.Cols] }; var n = new Col { Name = c.Name, Mask = c.Mask, K = u.Length, Numbers = u, V = [.. v.Select(x => x < 0 ? -1 : at[x])] }; tmp.Cols[i] = n;
            long list = ListCoder.Size(n) + Singles(tmp, i).Min(p => ColumnCoder.Size(tmp, i, p)); if (list < raw) { c.K = n.K; c.Numbers = u; c.V = n.V; }
        });
    }
    // ---- 単独の書き方 ----
    public static IEnumerable<Plan> Singles(Table t, int x)
    {
        var c = t.Cols[x]; int n = c.Domain; int first = -1; bool constant = true, up = true; int p = 0; foreach (int v in c.V) if (v >= 0) { if (first < 0) first = v; constant &= v == first; up &= v >= p; p = v; }
        if (first < 0) { yield return new(S.Const); yield break; } if (constant) { yield return new(S.Const, Value: first); yield break; }
        if (n > 0) { yield return new(S.Even); yield return new(S.Freq); yield return new(S.Runs); if (c.K > 0) yield return new(S.Fixed); }
        yield return new(S.Int); yield return new(S.Delta); if (up) yield return new(S.Asc);
    }
    /// 相手を使わない書き方をすべて測る。文脈なしの Ppm と Last も含む
    public static List<Cand> AloneCosts(Table t, int x, int[]? rows = null)
    {
        uint own = t.Cols[x].Mask >= 0 ? Bit(t.Cols[x].Mask) : 0; var o = Singles(t, x).Select(p => new Cand(p, own, ColumnCoder.Size(t, x, p, rows))).ToList(); if (o[0].P.S == S.Const) return o;
        var zero = new int[t.Rows]; foreach (var f in o.Where(z => z.P.S is S.Freq or S.Runs or S.Int or S.Delta).OrderBy(z => z.Bytes).Take(2).ToArray()) foreach (var r in new[] { R.Ppm, R.Last }) { var p = f.P with { R = r }; o.Add(new(p, own, ColumnCoder.Size(t, x, p, rows, zero))); }
        return o;
    }
    static bool Relational(Plan p) => p.S is not (S.Fixed or S.Const);
    static uint Bit(int i) => 1u << i;
    public static uint Need(Table t, Src s) => s.Kind switch { 1 => Bit(s.A), 2 => Bit(s.A) | (t.Cols[s.A].Fk == t ? Bit(s.B) : 0), 7 => Bit(s.A), 4 or 5 => Bit(t.Group), _ => 0 } ;

    // ---- 文脈の候補 ----
    public static IEnumerable<Src> Sources(Table t, int x)
    {
        for (int a = 0; a < t.Cols.Count; a++)
        {
            if (a == x || t.Cols[a].MaskOf == x || t.Cols[x].MaskOf == a) continue; yield return new(1, a);
            var f = t.Cols[a].Fk; if (f is not null) for (int b = 0; b < f.Cols.Count; b++) if (f != t || b != x && f.Cols[b].MaskOf != x && t.Cols[x].MaskOf != b) yield return new(2, a, b);
        }
        yield return new(3); if (t.Group >= 0 && t.Group != x) { yield return new(4); yield return new(5); }
    }
    // ---- 差が意味を持つ相手 ----
    public static IEnumerable<Src> Diffs(Table t, int x)
    {
        var c = t.Cols[x]; if (c.MaskOf >= 0 || c.Words is not null) yield break;
        if (c.Fk is null) { foreach (var s in Sources(t, x)) { var y = s.Kind == 1 ? t.Cols[s.A] : s.Kind == 2 ? t.Cols[s.A].Fk!.Cols[s.B] : null; if (y is not null && y.Fk is null && y.Words is null && y.MaskOf < 0) yield return s; } }
        else { yield return new(6); foreach (var s in Sources(t, x)) { var y = s.Kind == 1 ? t.Cols[s.A] : s.Kind == 2 ? t.Cols[s.A].Fk!.Cols[s.B] : null; if (y is not null && y.Fk == c.Fk) yield return s; } }
    }
    public static byte Sign(Table t, int x, Src s) { var c = t.Cols[x]; var b = Eval.Raw(t, s)!; bool up = true, down = true; for (int r = 0; r < t.Rows; r++) { int v = c.V[r]; if (v < 0) continue; long d = (c.Numbers is null ? v : c.Numbers[v]) - (long)b[r]; up &= d >= 0; down &= d <= 0; } return (byte)(up ? 1 : down ? 2 : 0); }

    // ---- 候補の絞り込みを 1 回の走査で探す ----
    public sealed record Found(Path P, double Inside, double BitsIn, uint Need);
    public static List<Found> Narrow(Table t, int x, double atLeast = 0.9)
    {
        var o = new List<Found>(); var c = t.Cols[x]; if (c.Fk is null || c.Fk == t) return o; var u = c.Fk;
        IEnumerable<(int d, int e, Table to)> Ends() { for (int d = 0; d < u.Cols.Count; d++) { var f = u.Cols[d].Fk; if (f is null) continue; yield return (d, -1, f); for (int e = 0; e < f.Cols.Count; e++) if (f.Cols[e].Fk is { } g) yield return (d, e, g); } }
        IEnumerable<(Src s, Table to)> Rows() { for (int a = 0; a < t.Cols.Count; a++) { if (a == x || t.Cols[a].Fk is not { } f || f == t) continue; yield return (new(1, a), f); for (int b = 0; b < f.Cols.Count; b++) if (f.Cols[b].Fk is { } g) { yield return (new(2, a, b), g); for (int z = 0; z < g.Cols.Count; z++) if (g.Cols[z].Fk is { } h) yield return (new(7, a, b, z), h); } } }
        foreach (var (d, e, to) in Ends())
        {
            Groups? g = null; foreach (var (s, st) in Rows())
            {
                if (st != to) continue; g ??= new Groups(Eval.Target(u, new(d, e, s, true))); var row = Eval.Of(t, s)!; long inside = 0, n = 0; double bits = 0; int miss = 0;
                for (int r = 0; r < t.Rows; r++) { int v = c.V[r]; if (v < 0) continue; n++; if (row[r] >= 0 && g.Key[v] == row[r]) { inside++; bits += Math.Log2(g.Count(row[r])); } else if (++miss > 1000 && inside < miss) break; }
                if (n > 0 && inside >= atLeast * n) o.Add(new(new(d, e, s, inside == n), (double)inside / n, bits / Math.Max(1, inside), Need(t, s)));
            }
        }
        return o;
    }

    // ---- 1 列の全候補を、全行で測る ----
    public static List<Cand> Column(Table t, int x, Func<Src, bool>? allow = null, int[]? rows = null, bool narrow = true, Action<Src, R, long, long>? log = null)
    {
        var o = AloneCosts(t, x, rows); var c = t.Cols[x]; uint own = c.Mask >= 0 ? Bit(c.Mask) : 0;
        if (o[0].P.S == S.Const) return o;
        if (narrow) foreach (var f in Narrow(t, x).OrderBy(f => f.BitsIn * f.Inside + (1 - f.Inside) * (BitOperations.Log2((uint)c.Domain) + 1)).Take(3)) { var g = new Groups(Eval.Target(c.Fk!, f.P)); foreach (var s in new[] { S.NarrowEven, S.NarrowFreq }) { var p = new Plan(s, Path: f.P); o.Add(new(p, own | f.Need, ColumnCoder.Size(t, x, p, rows, null, g))); } }
        var fall = Fallbacks(c, o); long alone = o.Min(z => z.Bytes);
        foreach (var s in Diffs(t, x)) if (allow is null || allow(s)) { var p = new Plan(S.Int, R.Diff, s, Sign: Sign(t, x, s)); long b = ColumnCoder.Size(t, x, p, rows); log?.Invoke(s, R.Diff, b, alone); o.Add(new(p, own | Need(t, s), b)); }
        foreach (var s in Sources(t, x))
        {
            if (allow is not null && !allow(s)) continue; var v = Eval.Of(t, s); var pre = v is null ? null : Eval.Dense(v); uint need = own | Need(t, s);
            bool strict = v is not null && rows is null && Strict(c, pre!);
            foreach (var r in Rels(c)) { if (r == R.Strict && !strict) continue; var f = fall.OrderBy(z => z.Bytes).First(); var p = new Plan(r == R.Split && f.P.S is not (S.Int or S.Delta) ? S.Freq : f.P.S, r, s, Path: f.P.Path); long b = ColumnCoder.Size(t, x, p, rows, pre); log?.Invoke(s, r, b, alone); o.Add(new(p, need | f.Need, b)); }
        }
        return o;
    }
    public static IEnumerable<R> Rels(Col c) { yield return R.Strict; yield return R.Last; yield return R.Split; yield return R.Ppm; if (c.Words is null && c.MaskOf < 0) yield return R.LastDiff; }
    static List<Cand> Fallbacks(Col c, List<Cand> single) { var f = single.Where(z => z.P.R == R.None && Relational(z.P) && z.P.S is not (S.Even or S.Asc)).ToList(); return f; }
    public static bool Strict(Col c, int[] ctx) { var k = new int[ctx.Length == 0 ? 0 : ctx.Max() + 1]; Array.Fill(k, -1); for (int r = 0; r < ctx.Length; r++) { int v = c.V[r]; if (v < 0) continue; if (k[ctx[r]] < 0) k[ctx[r]] = v; else if (k[ctx[r]] != v) return false; } return true; }

    /// 選んだ関係のまま、外れたときの書き方を選び直す。2 つ目の文脈も試す
    public static List<Cand> Polish(Table t, int x, List<Cand> c, bool pairs, int[]? rows = null)
    {
        var o = new List<Cand>(c); var best = c.Where(z => z.P.R != R.None && z.P.R != R.Diff).OrderBy(z => z.Bytes).Take(4).ToArray(); var single = c.Where(z => z.P.R == R.None && z.P.S is not (S.Fixed or S.Const or S.Asc)).OrderBy(z => z.Bytes).Take(4).ToArray();
        foreach (var b in best) foreach (var s in single) if (b.P.R != R.Split && s.P.S != b.P.S) { var p = b.P with { S = s.P.S, Path = s.P.Path }; o.Add(new(p, b.Need | s.Need, ColumnCoder.Size(t, x, p, rows))); }
        if (pairs)
        {
            var srcs = c.Where(z => (z.P.R is R.Ppm or R.Split or R.Last) && z.P.A.Kind > 0).OrderBy(z => z.Bytes).Select(z => z.P.A).Distinct().Take(6).ToArray(); var f = c.Where(z => z.P.R == R.Ppm && z.P.B.Kind == 0).OrderBy(z => z.Bytes).FirstOrDefault(); if (f is null) return o;
            for (int i = 0; i < srcs.Length; i++) for (int j = i + 1; j < srcs.Length; j++) foreach (var r in new[] { R.Ppm, R.Split, R.Last }) { if (r == R.Split && f.P.S >= S.NarrowEven) continue; var p = f.P with { R = r, A = srcs[i], B = srcs[j] }; o.Add(new(p, f.Need | Need(t, srcs[i]) | Need(t, srcs[j]), ColumnCoder.Size(t, x, p, rows))); }
        }
        return o;
    }

    // ---- 書く順。列の集合ごとの最良を求めるので、必ず最良になる(列が 18 以下) ----
    public static (TablePlan plan, long bytes) Order(Table t, List<Cand>[] c)
    {
        int n = t.Cols.Count; var s = c.Select(z => z.OrderBy(q => q.Bytes).ToArray()).ToArray(); var cost = new long[1 << n]; var from = new (int x, int k)[1 << n]; Array.Fill(cost, long.MaxValue); cost[0] = 0;
        for (int m = 0; m < 1 << n; m++) if (cost[m] < long.MaxValue) for (int x = 0; x < n; x++) if ((m >> x & 1) == 0) { int k = Array.FindIndex(s[x], q => (q.Need & ~(uint)m) == 0); if (k < 0) continue; long b = cost[m] + s[x][k].Bytes; if (b < cost[m | 1 << x]) { cost[m | 1 << x] = b; from[m | 1 << x] = (x, k); } }
        int at = (1 << n) - 1; var p = new TablePlan { Order = new int[n], Plans = new Plan[n] }; for (int i = n - 1; i >= 0; i--) { var (x, k) = from[at]; p.Order[i] = x; p.Plans[x] = s[x][k].P; at &= ~(1 << x); } return (p, cost[^1]);
    }
    /// 宣言の順。前の列だけを使う
    public static (TablePlan plan, long bytes) Declared(Table t, List<Cand>[] c)
    {
        int n = t.Cols.Count; var p = new TablePlan { Order = [.. Enumerable.Range(0, n)], Plans = new Plan[n] }; long sum = 0; for (int x = 0; x < n; x++) { var q = c[x].Where(z => (z.Need & ~(Bit(x) - 1)) == 0).MinBy(z => z.Bytes)!; p.Plans[x] = q.P; sum += q.Bytes; } return (p, sum);
    }
    /// 得の大きい組から取り、輪になるものは捨てる
    public static (TablePlan plan, long bytes) Greedy(Table t, List<Cand>[] c)
    {
        int n = t.Cols.Count; var need = new uint[n]; var pick = new Cand?[n]; var free = c.Select((z, x) => z.Where(q => (q.Need & ~(t.Cols[x].Mask >= 0 ? Bit(t.Cols[x].Mask) : 0)) == 0).MinBy(q => q.Bytes)!).ToArray();
        for (int x = 0; x < n; x++) need[x] = t.Cols[x].Mask >= 0 ? Bit(t.Cols[x].Mask) : 0;
        uint Reach(uint s) { while (true) { uint o = s; for (int i = 0; i < n; i++) if ((s >> i & 1) != 0) o |= need[i]; if (o == s) return s; s = o; } }
        foreach (var (q, x) in c.SelectMany((z, x) => z.Select(q => (q, x))).OrderByDescending(z => free[z.x].Bytes - z.q.Bytes)) { if (pick[x] is not null) continue; if (q.Bytes >= free[x].Bytes) { continue; } if ((Reach(q.Need) >> x & 1) != 0) continue; pick[x] = q; need[x] |= q.Need; }
        var p = new TablePlan { Order = new int[n], Plans = new Plan[n] }; uint done = 0; long sum = 0; for (int i = 0; i < n; i++) { int x = Enumerable.Range(0, n).First(j => (done >> j & 1) == 0 && (need[j] & ~done) == 0); p.Order[i] = x; done |= Bit(x); var q = pick[x] ?? free[x]; p.Plans[x] = q.P; sum += q.Bytes; } return (p, sum);
    }
    public static TablePlan Alone(Table t, List<Cand>[] c) { int n = t.Cols.Count; return new() { Order = [.. Enumerable.Range(0, n)], Plans = [.. c.Select(z => z.Where(q => q.Alone).MinBy(q => q.Bytes)!.P)] }; }
}
