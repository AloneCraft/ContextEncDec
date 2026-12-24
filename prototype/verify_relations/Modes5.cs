using System.Diagnostics; using System.Runtime.InteropServices; using System.Text; using System.Text.Json;
namespace ContextEncDec;
public static partial class Modes
{
    static void Each<T>(IEnumerable<T> j, Action<T> f) => Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(j.ToArray(), OneByOne), Search.Four, f);
    // 実物と、表の定義と、正解の値を書き出す
    public static void Export(Db db, string path)
    {
        var c = All(db, true); var one = c.Select(t => t.Select(l => l.Where(q => q.P.B.Kind == 0).ToList()).ToArray()).ToArray(); var alone = db.Tables.Select((t, i) => Search.Alone(t, c[i])).ToArray();
        foreach (var (n, p) in new[] { ("alone", alone), ("one", Orders(db, one)), ("two", Orders(db, c)) }) File.WriteAllBytes(path + "." + n + ".bin", Whole.Encode(db, p));
        File.WriteAllText(path + ".schema.json", JsonSerializer.Serialize(db.Tables.Select(t => new { name = t.Name, cols = t.Cols.Select(k => new { name = k.Name, fk = k.Fk?.Name, mask = k.Mask, maskof = k.MaskOf, text = k.Words is not null }) })));
        using var w = new BinaryWriter(File.Create(path + ".values.bin")); foreach (var t in db.Tables) foreach (var k in t.Cols) { w.Write(k.V.Length); foreach (int v in k.V) w.Write(v); w.Write(k.Numbers?.Length ?? -1); foreach (int v in k.Numbers ?? []) w.Write(v); w.Write(k.Words?.Length ?? -1); foreach (var v in k.Words ?? []) { w.Write(v.Length); w.Write(v); } }
        Console.WriteLine($"値の一覧 {Whole.Lists(db):N0}");
    }
    // 標本からの順を、報告の測定は「集合ごとの最良」で決めている。決まりの文章どおり「得の大きい組から」で決めるとどうなるか
    static TablePlan[] Confirmed(Db db, List<Cand>[][] c, TablePlan[] plan, int k)
    {
        var o = plan.Select(p => new TablePlan { Order = p.Order, Plans = (Plan[])p.Plans.Clone() }).ToArray();
        Each(db.Tables.SelectMany((t, i) => t.Cols.Select((_, x) => (t, i, x))), z =>
        {
            var (t, i, x) = z; uint done = 0; foreach (int y in plan[i].Order) { if (y == x) break; done |= 1u << y; } var single = c[i][x].Where(q => q.Alone).OrderBy(q => q.Bytes).Take(2); var top = c[i][x].Where(q => !q.Alone && (q.Need & ~done) == 0).OrderBy(q => q.Bytes).Take(k);
            o[i].Plans[x] = single.Concat(top).Select(q => q.P).MinBy(p => ColumnCoder.Size(t, x, p));
        }); return o;
    }
    public static void GreedySample(Db db, int from, int to)
    {
        var full = All(db); long best = Total(db, Orders(db, full)), alone = Total(db, [.. db.Tables.Select((t, i) => Search.Alone(t, full[i]))]); string P(long b) => $"{b:N0} ({100.0 * (alone - b) / (alone - best):F1}%)";
        Console.WriteLine($"単独 {alone:N0}、総当たり {best:N0}");
        for (int seed = from; seed <= to; seed++) foreach (int m in new[] { 4096, 16384 }) { var picks = db.Tables.ToDictionary(t => t, t => Pick(t, m, seed)); var c = All(db, false, t => picks[t]); var a = Orders(db, c); TablePlan[] g = [.. db.Tables.Select((t, i) => Search.Greedy(t, c[i]).plan)]; Console.WriteLine($" 標本 {m,6} 種 {seed}: 集合ごとの最良の順 {P(Total(db, a))} → 全行で確認 {P(Total(db, Confirmed(db, c, a, 3)))} / 得の大きい組から {P(Total(db, g))} → 全行で確認 {P(Total(db, Confirmed(db, c, g, 3)))}"); }
    }
    public static void Parts(Db db, int from, int to)
    {
        var full = All(db); long best = Total(db, Orders(db, full)), alone = Total(db, [.. db.Tables.Select((t, i) => Search.Alone(t, full[i]))]); foreach (var (m, part) in new[] { (256, 256), (1024, 256), (4096, 1), (4096, 16), (4096, 64), (4096, 256), (4096, 1024), (16384, 1) }) { var l = new List<string>(); for (int seed = from; seed <= to; seed++) l.Add($"{100.0 * (alone - Total(db, Orders(db, All(db, false, t => Pick(t, m, seed, part))))) / (alone - best):F1}"); Console.WriteLine($"  標本 {m,6} 行(続き {part,4}) 標本だけ、得の割合: " + string.Join(" / ", l)); }
    }
    public static Db Drop(Db d, string table, string col) { var t = d[table]; t.Cols.RemoveAll(c => c.Name == col); return d; }
    /// 単独の候補を増やしたとき、基準がどれだけ小さくなるか
    public static void Baseline(Db db)
    {
        long a = 0, b = 0; var gate = new object(); Each(db.Tables.SelectMany(t => t.Cols.Select((_, x) => (t, x))), z => { var (t, x) = z; var l = Search.AloneCosts(t, x); long p = l.Min(q => q.Bytes), q2 = p; var zero = new int[t.Rows]; foreach (var f in l.Where(q => q.P.R == R.None && q.P.S is S.Even or S.Freq or S.Runs or S.Int or S.Delta or S.Asc).Select(q => q.P).Distinct()) foreach (var r in new[] { R.Ppm, R.Last }) q2 = Math.Min(q2, ColumnCoder.Size(t, x, f with { R = r }, null, zero)); lock (gate) { a += p; b += q2; } }); Console.WriteLine($"  単独の最良 {a:N0} → 文脈なしの Ppm と Last を全部の書き方で試す {b:N0}");
    }
    // 行の並びを変える。keep: 親ごとのまとまりは保つ
    public static Db Shuffled(Db d, int seed, bool keep)
    {
        var o = d.Empty(); var perm = new Dictionary<Table, int[]>(); var inv = new Dictionary<Table, int[]>(); var g = new Random(seed);
        foreach (var t in d.Tables) { var key = new long[t.Rows]; for (int r = 0; r < t.Rows; r++) key[r] = g.NextInt64(1L << 31); if (keep && t.Group >= 0) { var f = t.Cols[t.Group]; for (int r = 0; r < t.Rows; r++) key[r] |= (long)inv[f.Fk!][f.V[r]] << 32; } var p = Enumerable.Range(0, t.Rows).ToArray(); Array.Sort(key, p); perm[t] = p; var q = new int[t.Rows]; for (int r = 0; r < p.Length; r++) q[p[r]] = r; inv[t] = q; }
        for (int i = 0; i < d.Tables.Count; i++) { var t = d.Tables[i]; var u = o.Tables[i]; u.Group = keep ? t.Group : -1; for (int x = 0; x < t.Cols.Count; x++) { var a = t.Cols[x]; var b = u.Cols[x]; b.Words = a.Words; b.Numbers = a.Numbers; for (int r = 0; r < t.Rows; r++) { int v = a.V[perm[t][r]]; b.V[r] = a.Fk is not null && v >= 0 ? inv[a.Fk][v] : v; } } }
        return o;
    }
    // 無関係な列にだまされるか。種を変えてくり返す
    public static void Fooled(Db db, int seeds)
    {
        foreach (int m in new[] { 4096, 16384 }) { double[] margins = [0, 0.02, 0.05]; for (int seed = 1; seed <= seeds; seed++)
        {
            var hit = new int[3]; var worst = new long[3]; var sum = new long[3]; var gate = new object(); var say = new List<string>(); int cols = 0;
            Each(db.Tables.Where(t => t.Rows > m).SelectMany(t => t.Cols.Select((_, x) => (t, x))), z =>
            {
                var (t, x) = z; var rows = Pick(t, m, seed); var single = Search.Singles(t, x).Where(p => p.S is S.Freq or S.Runs or S.Int or S.Delta).Select(p => (p, b: ColumnCoder.Size(t, x, p, rows))).ToArray(); if (single.Length == 0) return; var s0 = single.MinBy(q => q.b); var lone = Search.AloneCosts(t, x, rows).MinBy(q => q.Bytes)!; long bestB = long.MaxValue; Plan bestP = default; int[]? bestC = null;
                foreach (var s in Search.Sources(t, x).Where(s => s.Kind is 1 or 2)) { var mixed = (int[])Eval.Of(t, s)!.Clone(); new Random(seed * 7919 + x * 1000 + s.A * 50 + s.B).Shuffle(mixed); var d = Eval.Dense(mixed); foreach (var r in new[] { R.Last, R.Split, R.Ppm }) { var p = new Plan(r == R.Split && s0.p.S == S.Runs ? S.Freq : s0.p.S, r, s); long b = ColumnCoder.Size(t, x, p, rows, d); if (b < bestB) { bestB = b; bestP = p; bestC = d; } } }
                if (bestC is null) return; long f0 = ColumnCoder.Size(t, x, lone.P), f1 = ColumnCoder.Size(t, x, bestP, null, bestC);
                lock (gate) { cols++; for (int i = 0; i < 3; i++) if (bestB < lone.Bytes * (1 - margins[i])) { hit[i]++; sum[i] += f1 - f0; worst[i] = Math.Max(worst[i], f1 - f0); if (i == 1) say.Add($"{t.Name}.{t.Cols[x].Name} {lone.P.Text(t, x)} → {bestP.Text(t, x)} 標本 {lone.Bytes}→{bestB} 全行 {f0}→{f1}"); } }
            });
            Console.WriteLine($"  標本 {m,6} 種 {seed,2} 列 {cols}: " + string.Join("  ", margins.Select((q, i) => $"余裕 {q:P0} だまされた {hit[i]}、全行の増減 {sum[i]:+#,0;-#,0;0}、最悪 {worst[i]:+#,0;-#,0;0}")) + "  " + string.Join(" | ", say));
        } }
        // 混ぜた列でも得になる組の中身
        var bag = new System.Collections.Concurrent.ConcurrentBag<(long gain, string s)>();
        Each(db.Tables.Where(t => t.Rows >= 1000).SelectMany(t => t.Cols.Select((_, x) => (t, x))), z => { var (t, x) = z; var l = Search.AloneCosts(t, x); var lone = l.MinBy(q => q.Bytes)!; if (lone.Bytes < 100) return; foreach (var f in l.Where(q => q.P.R == R.None && q.P.S is S.Freq or S.Runs or S.Int or S.Delta).Select(q => q.P.S).Distinct()) foreach (int kinds in new[] { 1, 2, 8 }) { var g = new Random(x); var ctx = new int[t.Rows]; for (int r = 0; r < ctx.Length; r++) ctx[r] = g.Next(kinds); ctx = Eval.Dense(ctx); foreach (var r in new[] { R.Split, R.Ppm, R.Last }) { if (r == R.Split && f == S.Runs) continue; long b = ColumnCoder.Size(t, x, new(f, r, new(1, x)), null, ctx); if (b < lone.Bytes) bag.Add((lone.Bytes - b, $"{t.Name}.{t.Cols[x].Name} 単独 {lone.P.Text(t, x)} {lone.Bytes:N0} → でたらめな {kinds} 種の文脈 {f}+{r} {b:N0}")); } } });
        Console.WriteLine($"  でたらめな数を文脈にして、単独の最良より小さくなった組 {bag.Count}"); foreach (var q in bag.OrderByDescending(q => q.gain).Take(12)) Console.WriteLine("    " + q.s);
    }
    // 塊: 4 つの書き方すべてに、すべての行を学ばせた場合の大きさ(選択の印は 1 塊 2 ビットで数える)
    public static void BlockAll(Db db)
    {
        var c = All(db, true); var plan = Orders(db, c); int[] sizes = [1024, 4096, 16384]; var sum = new double[4]; var gate = new object();
        Each(db.Tables.SelectMany((t, i) => t.Cols.Select((_, x) => (t, i, x))).Where(z => z.t.Rows >= 16384 && plan[z.i].Plans[z.x].S != S.Const), z =>
        {
            var (t, i, x) = z; int at = Array.IndexOf(plan[i].Order, x); uint done = 0; for (int k = 0; k < at; k++) done |= 1u << plan[i].Order[k]; var ok = c[i][x].Where(q => (q.Need & ~done) == 0 && q.P.S != S.Fixed).OrderBy(q => q.Bytes).ToArray();
            var menu = new List<Plan> { ok[0].P }; foreach (var q in ok) if (menu.Count < 4 && menu.All(p => p.R != q.P.R || p.S != q.P.S && p.R == R.None || p.A != q.P.A && p.B != q.P.B && menu.Count(e => e.R == q.P.R) < 2)) menu.Add(q.P); while (menu.Count < 4) menu.Add(menu[0]);
            double basis = ColumnCoder.Size(t, x, plan[i].Plans[x]); var got = new double[3];
            for (int s = 0; s < 3; s++) { int n = (t.Rows + sizes[s] - 1) / sizes[s]; var kept = new double[4, n]; for (int m = 0; m < 4; m++) { var one = new ColumnCoder(t, x, menu[m]); double before = 0; var cost = new CostCoder(); for (int b = 0; b < n; b++) { one.Part(ref cost, b * sizes[s], Math.Min(t.Rows, (b + 1) * sizes[s])); kept[m, b] = cost.Bits - before; before = cost.Bits; } } for (int b = 0; b < n; b++) got[s] += (Enumerable.Range(0, 4).Min(m => kept[m, b]) + 2) / 8; }
            lock (gate) { sum[0] += basis; for (int s = 0; s < 3; s++) sum[s + 1] += got[s]; }
        });
        Console.WriteLine($"  表全体で 1 つ {sum[0]:N0}"); for (int s = 0; s < 3; s++) Console.WriteLine($"  塊 {sizes[s],6}: 4 つとも全行を学ぶ {sum[s + 1]:N0} ({sum[s + 1] / sum[0] - 1:P2})(理論の符号長)");
    }
    // 回数だけの見積もりの別案。Ppm の費用を、行の順を使わずに回数から計算する
    static List<Cand>[][] ByCounts(Db db, Func<Table, int[]> pick, bool scale)
    {
        var o = db.Tables.Select(t => new List<Cand>[t.Cols.Count]).ToArray();
        Each(db.Tables.SelectMany((t, i) => t.Cols.Select((_, x) => (t, i, x))), z =>
        {
            var (t, i, x) = z; var rows = pick(t); var c = t.Cols[x]; uint own = c.Mask >= 0 ? 1u << c.Mask : 0; var l = Search.AloneCosts(t, x, rows); o[i][x] = l; if (l[0].P.S == S.Const) return; var b = l.Where(q => q.P.R == R.None && q.P.S is S.Freq or S.Runs or S.Int or S.Delta).MinBy(q => q.Bytes)!; int n = rows.Count(r => c.V[r] >= 0); if (n == 0) return; double each = b.Bytes * 8.0 / n;
            var lg = new double[n + 2]; for (int k = 2; k < lg.Length; k++) lg[k] = lg[k - 1] + Math.Log2(k);          // lg[k] = log2(k!)
            foreach (var s in Search.Sources(t, x).Where(s => s.Kind is 1 or 2))
            {
                var ctx = Eval.Of(t, s)!; var pair = new Dictionary<long, int>(); var one = new Dictionary<int, (int n, int d, double f)>(); foreach (int r in rows) if (c.V[r] >= 0) CollectionsMarshal.GetValueRefOrAddDefault(pair, (long)ctx[r] << 32 | (uint)c.V[r], out _)++;
                foreach (var (k, m) in pair) { ref var q = ref CollectionsMarshal.GetValueRefOrAddDefault(one, (int)(k >> 32), out _); q = (q.n + m, q.d + 1, q.f + lg[m - 1]); }
                // 新しい値は単独で書く。当たりは、その時点の回数の割合で書く。当たり外れの印は、(値の種類、行数)の桁ごとの割合で見積もる
                double h = pair.Count * each; var flag = new Dictionary<int, (double hit, double miss)>(); foreach (var q in one.Values) { h += lg[q.n - 1] - q.f - lg[q.d - 1]; int key = Math.Min(q.d, 7) * 16 + Math.Min(System.Numerics.BitOperations.Log2((uint)q.n), 15); ref var w = ref CollectionsMarshal.GetValueRefOrAddDefault(flag, key, out _); w = (w.hit + q.n - q.d, w.miss + q.d - 1); }
                foreach (var (a, e) in flag.Values) if (a > 0 && e > 0) h -= a * Math.Log2(a / (a + e)) + e * Math.Log2(e / (a + e)); o[i][x].Add(new(new(b.P.S, R.Ppm, s), own | Search.Need(t, s), (long)(h / 8)));
            }
        }); return o;
    }
    public static void Counts(Db db)
    {
        var full = All(db); long alone = Total(db, [.. db.Tables.Select((t, i) => Search.Alone(t, full[i]))]); Func<Table, Src, bool> only = (_, s) => s.Kind is 1 or 2;
        List<Cand>[][] Ppm(List<Cand>[][] c) => [.. c.Select(t => t.Select(l => l.Where(q => q.Alone || q.P.R == R.Ppm && q.P.S < S.NarrowEven).ToList()).ToArray())]; long best = Total(db, Orders(db, Ppm(All(db, false, null, false, only)))); string Q(long b) => $"{b:N0} ({100.0 * (alone - b) / (alone - best):F1}%)";
        Func<Table, int[]> every = t => [.. Enumerable.Range(0, t.Rows)]; Console.WriteLine($"  全行: 実測 {Q(best)}、報告の数式 {Q(Total(db, Orders(db, ByEntropy(db, every, true))))}、回数からの別の見積もり {Q(Total(db, Orders(db, ByCounts(db, every, false))))}");
        foreach (int m in new[] { 4096, 16384 }) for (int seed = 1; seed <= 3; seed++) { var picks = db.Tables.ToDictionary(t => t, t => Pick(t, m, seed)); Console.WriteLine($"  標本 {m,6} 種 {seed}: 実測 {Q(Total(db, Orders(db, Ppm(All(db, false, t => picks[t], false, only)))))}、報告の数式 {Q(Total(db, Orders(db, ByEntropy(db, t => picks[t], true))))}、別の見積もり {Q(Total(db, Orders(db, ByCounts(db, t => picks[t], false))))}"); }
    }
    // ---- 別の種類のデータ ----
    public static Db Git(string log)
    {
        var b = new Builder("git"); var au = b.Add("Author"); var auN = au.Num("Id"); var fo = b.Add("Folder"); var foP = fo.Num("Parent", fo.Table); var foN = fo.Text("Name"); var fi = b.Add("File"); var fiF = fi.Num("Folder", fo.Table); var fiN = fi.Text("Stem"); var fiE = fi.Text("Ext");
        var co = b.Add("Commit"); var coA = co.Num("Author", au.Table); var coT = co.Num("AuthorTime"); var coC = co.Num("CommitTime"); var ch = b.Add("Change"); var chC = ch.Num("Commit", co.Table); var chF = ch.Num("File", fi.Table); var chA = ch.Num("Added"); var chD = ch.Num("Deleted");
        var A = new Dictionary<string, int>(); var F = new Dictionary<string, int>(); var D = new Dictionary<string, int>(); static byte[] U(string s) => Encoding.UTF8.GetBytes(s);
        var commits = new List<(string a, int t, int c, List<(string p, int x, int y)> l)>(); foreach (string s in File.ReadLines(log)) { if (s.StartsWith('@')) { var p = s[1..].Split('|'); commits.Add((p[0], int.Parse(p[1]), int.Parse(p[2]), [])); } else if (s.Length > 0) { var p = s.Split('\t'); if (p.Length == 3) commits[^1].l.Add((p[2], p[0] == "-" ? 0 : int.Parse(p[0]), p[1] == "-" ? 0 : int.Parse(p[1]))); } }
        int Folder(string p) { if (D.TryGetValue(p, out int i)) return i; int k = p.LastIndexOf('/'), up = p == "" ? -1 : Folder(k < 0 ? "" : p[..k]); i = D[p] = foP.Count; foP.Add(up); foN.Add(U(p[(k + 1)..])); return i; }
        foreach (string p in commits.SelectMany(c => c.l.Select(q => q.p)).Distinct().Order(StringComparer.Ordinal)) { int k = p.LastIndexOf('/'); int f = Folder(k < 0 ? "" : p[..k]); string n = p[(k + 1)..]; F[p] = fiF.Count; fiF.Add(f); fiN.Add(U(System.IO.Path.GetFileNameWithoutExtension(n))); fiE.Add(U(System.IO.Path.GetExtension(n))); }
        foreach (var c in commits) { if (!A.TryGetValue(c.a, out int a)) { a = A[c.a] = auN.Count; auN.Add(a); } int me = coA.Count; coA.Add(a); coT.Add(c.t); coC.Add(c.c); foreach (var (p, x, y) in c.l) { chC.Add(me); chF.Add(F[p]); chA.Add(x); chD.Add(y); } }
        return b.Done();
    }
    public static Db Sales(int seed)
    {
        var g = new Random(seed); var b = new Builder("sales"); var cu = b.Add("Customer"); var cuR = cu.Num("Rank"); var ad = b.Add("Address"); var adC = ad.Num("Customer", cu.Table); var adZ = ad.Num("City"); var pr = b.Add("Product"); var prP = pr.Num("Price"); var prC = pr.Num("Category"); var or = b.Add("Order"); var orC = or.Num("Customer", cu.Table); var orA = or.Num("Address", ad.Table); var orD = or.Num("Date"); var orS = or.Num("Ship"); var li = b.Add("Line"); var liO = li.Num("Order", or.Table); var liN = li.Num("No"); var liP = li.Num("Product", pr.Table); var liQ = li.Num("Qty"); var liU = li.Num("UnitPrice");
        var first = new List<int>(); var count = new List<int>(); for (int c = 0; c < 20000; c++) { cuR.Add(g.Next(4)); first.Add(adC.Count); int k = 1 + g.Next(4); count.Add(k); for (int j = 0; j < k; j++) { adC.Add(c); adZ.Add(g.Next(1500)); } } for (int p = 0; p < 5000; p++) { prP.Add(100 + 10 * g.Next(5000)); prC.Add(g.Next(40)); }
        int day = 0; for (int o = 0; o < 60000; o++) { int c = (int)(20000 * Math.Pow(g.NextDouble(), 1.5)); orC.Add(c); orA.Add(first[c] + (g.NextDouble() < 0.7 ? 0 : g.Next(count[c]))); if (g.Next(40) == 0) day++; orD.Add(day); orS.Add(day + g.Next(5)); int n = 1 + g.Next(5); for (int j = 0; j < n; j++) { liO.Add(o); liN.Add(j + 1); int p = (int)(5000 * Math.Pow(g.NextDouble(), 2)); liP.Add(p); liQ.Add(1 + g.Next(g.Next(1, 12))); liU.Add(g.Next(20) == 0 ? prP[p] * 9 / 10 : prP[p]); } }
        return b.Done();
    }
    /// 排他の参照(種類ごとに NULL 可の外部キーへ分けた組)の印を、1 つの「種類」の列にまとめたときの大きさ
    public static void Unions(Db db)
    {
        (string t, string[] c)[] u = [("TypeRef", ["ScopeAsm", "ScopeType"]), ("TypeDef", ["BaseDef", "BaseRef", "BaseSpec"]), ("InterfaceImpl", ["Def", "Ref", "Spec"]), ("MemberRef", ["ParentRef", "ParentSpec", "ParentDef"]), ("MethodSpec", ["Def", "Ref"]), ("Event", ["TypeDef", "TypeRef", "TypeSpec"]), ("MethodImpl", ["DeclDef", "DeclRef"]), ("GenericParam", ["OwnerType", "OwnerMethod"]), ("Constant", ["Field", "Param"]), ("CustomAttribute", ["CtorDef", "CtorRef"])];
        var all = All(db); var best = Orders(db, all); long a0 = 0, a1 = 0, b0 = 0; int marks = 0; foreach (var (n, cs) in u)
        {
            int i = db.Tables.FindIndex(t => t.Name == n); if (i < 0) continue; var t = db.Tables[i]; var alone = Search.Alone(t, all[i]); long s0 = 0, s1 = 0; var kind = new int[t.Rows]; int k = 0; foreach (string c in cs) { int x = t.At(c + "?"); k++; int y = t.At(c); for (int r = 0; r < t.Rows; r++) if (t.Cols[y].V[r] >= 0) kind[r] = k; if (x < 0) continue; marks++; s0 += ColumnCoder.Size(t, x, alone.Plans[x]); s1 += ColumnCoder.Size(t, x, best[i].Plans[x]); }
            var v = Eval.Dense(kind); var tmp = new Table { Name = n, Rows = t.Rows, Group = t.Group, Cols = [.. t.Cols, new Col { Name = "Kind", K = v.Max() + 1, V = v }] }; long one = Search.AloneCosts(tmp, tmp.Cols.Count - 1).Min(q => q.Bytes); Console.WriteLine($"  {n,-16} 印ごとに単独 {s0,7:N0} → 関係 {s1,7:N0} / 1 つの種類の列を単独で {one,7:N0}"); a0 += s0; a1 += s1; b0 += one;
        }
        Console.WriteLine($"  合計({marks} 個の印) 印ごとに単独 {a0:N0} → 関係 {a1:N0} / 種類の列を単独で {b0:N0}"); long m0 = 0, m1 = 0; for (int i = 0; i < db.Tables.Count; i++) { var t = db.Tables[i]; var alone = Search.Alone(t, all[i]); for (int x = 0; x < t.Cols.Count; x++) if (t.Cols[x].MaskOf >= 0) { m0 += ColumnCoder.Size(t, x, alone.Plans[x]); m1 += ColumnCoder.Size(t, x, best[i].Plans[x]); } } Console.WriteLine($"  全部の印 {m0:N0} → {m1:N0}");
    }
}
