using System.Diagnostics; using System.Runtime.InteropServices;
namespace ContextEncDec;
public static partial class Modes
{
    static string Key(Table t, int x, Src s) => $"{t.Name}: {s.Text(t)} => {t.Cols[x].Name}";
    /// (文脈の種類、同じ文脈が 2 回以上出た行、各文脈の最多の値と違う行、対象の行)
    static (int kinds, int repeats, int errors, int n, int pairs) Count(int[] x, int[] ctx, int[]? rows)
    {
        var at = new Dictionary<int, Dictionary<int, int>>(); int n = 0, total = rows?.Length ?? x.Length;
        for (int i = 0; i < total; i++) { int r = rows is null ? i : rows[i]; if (x[r] < 0) continue; n++; ref var d = ref CollectionsMarshal.GetValueRefOrAddDefault(at, ctx[r], out _); d ??= []; CollectionsMarshal.GetValueRefOrAddDefault(d, x[r], out _)++; }
        int hit = 0, pairs = 0; foreach (var d in at.Values) { hit += d.Values.Max(); pairs += d.Count; } return (at.Count, n - at.Count, n - hit, n, pairs);
    }
    public static int[] Pick(Table t, int m, int seed, int part = 256)
    {
        if (t.Rows <= m) return [.. Enumerable.Range(0, t.Rows)]; var g = new Random(seed); var b = Enumerable.Range(0, (t.Rows + part - 1) / part).ToArray(); g.Shuffle(b); return [.. b.Take(Math.Max(1, m / part)).Order().SelectMany(i => Enumerable.Range(i * part, Math.Min(part, t.Rows - i * part)))];
    }
    public static int FdSeed = 0, FdPart = 64;
    public static void Dependencies(Db db)
    {
        int all = 0, strict = 0, p99 = 0, p95 = 0; var show = new List<(double order, string text)>(); int maskAll = 0, maskStrict = 0, masks = 0, maskSolved = 0; var same = new List<string>(); var maskShow = new List<string>();
        int columns = 0, solved = 0, solvedSame = 0; var tests = new List<(Table t, int x, Src s, int[] ctx, bool strict)>();
        foreach (var t in db.Tables.Where(t => t.Rows >= 100)) for (int x = 0; x < t.Cols.Count; x++)
        {
            var c = t.Cols[x]; bool mask = c.MaskOf >= 0; var top = c.V.Where(v => v >= 0).GroupBy(v => v).Select(q => q.Count()).DefaultIfEmpty(0).Max(); int n = c.V.Count(v => v >= 0); if (n < 100 || top == n) continue; bool any = false, anySame = false; if (mask) masks++; else columns++;
            foreach (var s in Search.Sources(t, x).Where(s => s.Kind is 1 or 2))
            {
                var ctx = Eval.Of(t, s)!; var (kinds, repeats, errors, m, _) = Count(c.V, ctx, null); if (repeats < 0.1 * m) continue;               // ほぼ毎回違う列は、決めているように見えるだけ
                double share = 1 - (double)errors / m, plain = (double)top / m; if (mask) maskAll++; else all++; tests.Add((t, x, s, ctx, errors == 0));
                if (errors == 0) { any = true; anySame |= s.Kind == 1; if (mask) { maskStrict++; maskShow.Add(Key(t, x, s)); } else { strict++; show.Add((0, $"{Key(t, x, s)}  文脈 {kinds:N0} 種、くり返し {repeats:N0} 行")); } }
                else if (!mask && plain < 0.95) { if (share >= 0.99) { p99++; show.Add((1 - share, $"{Key(t, x, s)}  {share:P2} (何も見ないと {plain:P1})")); } else if (share >= 0.95) p95++; }
            }
            if (any) { if (mask) maskSolved++; else solved++; } if (anySame && !mask) solvedSame++;
        }
        Console.WriteLine($"値の列: 調べた組 {all}、完全に決まる {strict}、99% 以上 {p99}、95% 以上 {p95}。列 {columns} のうち、どれか 1 列で完全に決まる {solved}(同じ行の列だけなら {solvedSame})");
        Console.WriteLine($"有無の印: 調べた組 {maskAll}、完全に決まる {maskStrict}。印 {masks} のうち、完全に決まる {maskSolved}");
        foreach (var s in show.OrderBy(s => s.order).Take(60)) Console.WriteLine("   " + s.text); Console.WriteLine("  有無の印: " + string.Join(" / ", maskShow.Take(60)));
        Console.WriteLine("標本で「完全に決まる」に見えた組が、全体でも正しい割合(5 通りの標本の合計。標本より大きい表だけ)");
        foreach (int m in new[] { 256, 1024, 4096, 16384 }) foreach (int need in new[] { 1, 32, 256 })
        {
            int seen = 0, ok = 0, missed = 0; for (int seed = 0; seed < 5; seed++) { var picks = db.Tables.ToDictionary(t => t, t => Pick(t, m, seed + FdSeed, FdPart)); foreach (var z in tests.Where(z => z.t.Rows > m)) { var q = Count(z.t.Cols[z.x].V, z.ctx, picks[z.t]); bool look = q.errors == 0 && q.repeats >= need; if (look) { seen++; if (z.strict) ok++; } else if (z.strict) missed++; } }
            Console.WriteLine($"   標本 {m,6} 行、くり返し {need,3} 行以上: 見えた {seen,5}、全体でも正しい {ok,4} ({(seen == 0 ? 0 : 100.0 * ok / seen):F1}%)、本物の見落とし {missed}");
        }
    }

    /// 文脈の列を行の間で混ぜ、値の分布を保ったまま無関係にする
    public static void Noise(Db db)
    {
        var bag = new System.Collections.Concurrent.ConcurrentBag<(R r, int kinds, int n, long alone, long got, long real)>(); var jobs = db.Tables.Where(t => t.Rows >= 1000).SelectMany(t => t.Cols.Select((c, x) => (t, x))).ToArray();
        Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(jobs, System.Collections.Concurrent.EnumerablePartitionerOptions.NoBuffering), Search.Four, z =>
        {
            var (t, x) = z; var c = t.Cols[x]; var single = Search.Singles(t, x).Where(p => p.S is S.Freq or S.Runs or S.Int or S.Delta).Select(p => (p, b: ColumnCoder.Size(t, x, p))).ToArray(); if (single.Length == 0 || single.Min(q => q.b) < 100) return; var best = single.MinBy(q => q.b); long lone = Search.AloneCosts(t, x).Min(q => q.Bytes); int n = c.V.Count(v => v >= 0);
            foreach (var s in Search.Sources(t, x).Where(s => s.Kind is 1 or 2))
            {
                var ctx = Eval.Of(t, s)!; var mixed = (int[])ctx.Clone(); new Random(x * 1000 + s.A * 50 + s.B).Shuffle(mixed); var d = Eval.Dense(mixed); var e = Eval.Dense(ctx); int kinds = d.Max() + 1; if (kinds < 2) continue;
                foreach (var r in new[] { R.Last, R.Split, R.Ppm }) { var p = new Plan(r == R.Split && best.p.S is S.Runs ? S.Freq : best.p.S, r, s); bag.Add((r, kinds, n, lone, ColumnCoder.Size(t, x, p, null, d), ColumnCoder.Size(t, x, p, null, e))); }
            }
        });
        Console.WriteLine("無関係にした列を文脈に使った結果。損 = 単独の最良より増えた割合。「元の列」は混ぜる前の同じ組");
        Console.WriteLine($"  {"書き方",-6} {"文脈の種類",-14} {"組",6} {"増加(合計)",12} {"中央値",9} {"最悪",9} {"得になった組",12} | 元の列: {"増減(合計)",10} {"損の組",6}");
        foreach (var r in new[] { R.Last, R.Split, R.Ppm }) foreach (var (lo, hi) in new[] { (2, 8), (9, 64), (65, 1024), (1025, 16384), (16385, int.MaxValue) })
        {
            var q = bag.Where(b => b.r == r && b.kinds >= lo && b.kinds <= hi).ToArray(); if (q.Length == 0) continue; var l = q.Select(b => (double)b.got / b.alone - 1).Order().ToArray();
            Console.WriteLine($"  {r,-6} {lo + "〜" + (hi == int.MaxValue ? "" : hi),-14} {q.Length,6} {(double)q.Sum(b => b.got) / q.Sum(b => b.alone) - 1,12:P1} {l[l.Length / 2],9:P1} {l[^1],9:P0} {q.Count(b => b.got < b.alone),12} | {(double)q.Sum(b => b.real) / q.Sum(b => b.alone) - 1,10:P1} {q.Count(b => b.real >= b.alone),6}");
        }
        var none = bag.ToArray(); Console.WriteLine($"  全体: 混ぜた組で得に見えたもの {none.Count(b => b.got < b.alone)} / {none.Length}、その得の最大 {none.Max(b => b.alone - b.got):N0} バイト。元の列で損の組 {none.Count(b => b.real >= b.alone)} / {none.Length} ({100.0 * none.Count(b => b.real >= b.alone) / none.Length:F1}%)");
    }

    public static void ForeignKeys(Db db)
    {
        Console.WriteLine("外部キーの書き方ごとの大きさ(バイト)。空欄は使えない。候補は、絞り込みの後の 1 行あたりの平均ビット");
        Console.WriteLine($"  {"列",-26}{"行",8}{"Even",9}{"Freq",9}{"Runs",9}{"Asc",9}{"Delta",9}{"絞りEven",9}{"絞りFreq",9}{"絞+関係",9}{"関係込み",9}  絞り込み / 関係込みの書き方");
        var win = new Dictionary<string, int>(); long[] sum = new long[4];
        foreach (var t in db.Tables) for (int x = 0; x < t.Cols.Count; x++)
        {
            var c = t.Cols[x]; if (c.Fk is null || t.Rows < 100) continue; var q = Search.Polish(t, x, Search.Column(t, x), false); long? B(S s) => q.Where(z => z.P.S == s && z.P.R == R.None).Select(z => (long?)z.Bytes).Min(); var f = Search.Narrow(t, x).OrderBy(z => z.BitsIn * z.Inside + (1 - z.Inside) * 20).FirstOrDefault();
            var best = q.MinBy(z => z.Bytes)!; long? nr = q.Where(z => z.P.S >= S.NarrowEven && z.P.R != R.None).Select(z => (long?)z.Bytes).Min(); var single = q.Where(z => z.P.A.Kind == 0).MinBy(z => z.Bytes)!; { string w = single.P.S + (single.P.R == R.None ? "" : "+" + single.P.R); win[w] = win.GetValueOrDefault(w) + 1; }
            Console.WriteLine($"  {t.Name + "." + c.Name,-26}{c.V.Count(v => v >= 0),8:N0}" + string.Concat(new[] { B(S.Even), B(S.Freq), B(S.Runs), B(S.Asc), B(S.Delta), B(S.NarrowEven), B(S.NarrowFreq), nr, best.Bytes }.Select(v => v is null ? "         " : $"{v,9:N0}")) + $"  {(f is null ? "-" : f.P.Text(t, x) + $" {f.Inside:P1} {f.BitsIn:F1}")} / {best.P.Text(t, x)}");
            sum[0] += q.Where(z => z.P.S == S.Runs && z.P.R == R.None).Select(z => z.Bytes).DefaultIfEmpty(single.Bytes).Min(); sum[1] += q.Where(z => z.Alone).Min(z => z.Bytes); sum[2] += single.Bytes; sum[3] += best.Bytes;
        }
        Console.WriteLine($"  合計: 既定の Runs だけ {sum[0]:N0}、絞り込みなしの最良 {sum[1]:N0}、絞り込みも選ぶ {sum[2]:N0}、関係も使う {sum[3]:N0}。単独の最良の内訳 " + string.Join("、", win.Select(w => w.Key + " " + w.Value)));
    }

    // ---- 標本で選ぶ ----
    static long Total(Db db, TablePlan[] p) { long[] s = new long[db.Tables.Count]; Parallel.For(0, s.Length, Search.Four, i => { var t = db.Tables[i]; for (int x = 0; x < t.Cols.Count; x++) s[i] += ColumnCoder.Size(t, x, p[i].Plans[x]); }); return s.Sum(); }
    static TablePlan[] Orders(Db db, List<Cand>[][] c) => [.. db.Tables.Select((t, i) => Search.Order(t, c[i]).plan)];
    /// 数えた回数だけから大きさを見積もる。pairs: 新しい組ごとに、単独で書く費用を足すか
    static List<Cand>[][] ByEntropy(Db db, Func<Table, int[]> pick, bool pairs)
    {
        var o = db.Tables.Select(t => new List<Cand>[t.Cols.Count]).ToArray(); var jobs = db.Tables.SelectMany((t, i) => t.Cols.Select((_, x) => (t, i, x))).ToArray();
        Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(jobs, System.Collections.Concurrent.EnumerablePartitionerOptions.NoBuffering), Search.Four, z =>
        {
            var (t, i, x) = z; var rows = pick(t); var c = t.Cols[x]; uint own = c.Mask >= 0 ? 1u << c.Mask : 0; var l = Search.AloneCosts(t, x, rows); o[i][x] = l; if (l[0].P.S == S.Const) return;
            var b = l.Where(q => q.P.R == R.None && q.P.S is S.Freq or S.Runs or S.Int or S.Delta).MinBy(q => q.Bytes)!; int n = rows.Count(r => c.V[r] >= 0); if (n == 0) return; double each = b.Bytes * 8.0 / n; int count = 0; var f = new Dictionary<int, int>(); foreach (int r in rows) if (c.V[r] >= 0) { count++; CollectionsMarshal.GetValueRefOrAddDefault(f, c.V[r], out _)++; }
            foreach (var s in Search.Sources(t, x).Where(s => s.Kind is 1 or 2))
            {
                var ctx = Eval.Of(t, s)!; var pair = new Dictionary<long, int>(); var one = new Dictionary<int, int>(); foreach (int r in rows) if (c.V[r] >= 0) { CollectionsMarshal.GetValueRefOrAddDefault(pair, (long)ctx[r] << 32 | (uint)c.V[r], out _)++; CollectionsMarshal.GetValueRefOrAddDefault(one, ctx[r], out _)++; }
                double h = 0; foreach (var (k, m) in pair) h -= m * Math.Log2((double)m / one[(int)(k >> 32)]); if (pairs) h += pair.Count * (each + 1); o[i][x].Add(new(new(b.P.S, R.Ppm, s), own | Search.Need(t, s), (long)(h / 8)));
            }
        });
        return o;
    }
    public static void Sample(Db db, int seeds)
    {
        var w = Stopwatch.StartNew(); var full = All(db); double fullTime = w.Elapsed.TotalSeconds; var oracle = Orders(db, full); long best = Total(db, oracle), alone = Total(db, [.. db.Tables.Select((t, i) => Search.Alone(t, full[i]))]); long real = Real(db, oracle) - Whole.Lists(db);
        Console.WriteLine($"基準: 単独の最良 {alone:N0}、全行で全候補を試した最良 {best:N0} バイト(見出し込みの実物 {real:N0})、{fullTime:F1} 秒。得 {alone - best:N0} バイト");
        void Show(string n, long b, double sec, string more = "") => Console.WriteLine($"  {n,-44} {b,11:N0}  得の {100.0 * (alone - b) / (alone - best),6:F1}%  {sec,5:F1} 秒 {more}");
        Func<Table, int[]> everything = t => [.. Enumerable.Range(0, t.Rows)]; w.Restart(); Show("全行の条件つき情報量だけで選ぶ", Total(db, Orders(db, ByEntropy(db, everything, false))), w.Elapsed.TotalSeconds); w.Restart(); Show("全行の数式(情報量+新しい組×単独の費用)", Total(db, Orders(db, ByEntropy(db, everything, true))), w.Elapsed.TotalSeconds);
        foreach (int m in new[] { 1024, 4096, 16384 }) for (int seed = 1; seed <= seeds; seed++)
        {
            var picks = db.Tables.ToDictionary(t => t, t => Pick(t, m, seed)); Console.WriteLine($" 標本 {m:N0} 行(256 行ずつの塊)、種 {seed}。標本より大きい表は {db.Tables.Count(t => t.Rows > m)} 個");
            w.Restart(); Show("標本の条件つき情報量だけ", Total(db, Orders(db, ByEntropy(db, t => picks[t], false))), w.Elapsed.TotalSeconds); w.Restart(); Show("標本の数式", Total(db, Orders(db, ByEntropy(db, t => picks[t], true))), w.Elapsed.TotalSeconds);
            w.Restart(); var c = All(db, false, t => picks[t]); var plan = Orders(db, c); double sec = w.Elapsed.TotalSeconds; Show("標本を実際に書いて選ぶ", Total(db, plan), sec);
            foreach (int k in new[] { 1, 3, 8 }) { w.Restart(); var top = Confirm(db, c, k, out int evals); var p = Orders(db, top); double s2 = w.Elapsed.TotalSeconds; Show($"標本で選び、上位 {k} 個を全行で確かめる", Total(db, p), sec + s2, $"全行の試し {evals}"); }
            Holdout(db, plan, c, picks, m);
        }
        w.Restart(); foreach (int k in new[] { 1, 3 }) { var top = Confirm(db, ByEntropy(db, t => Pick(t, 16384, 1), true), k, out int evals); Show($"標本 16,384 の数式で選び、上位 {k} 個を全行で確かめる", Total(db, Orders(db, top)), w.Elapsed.TotalSeconds, $"全行の試し {evals}"); w.Restart(); }
    }
    static List<Cand>[][] Confirm(Db db, List<Cand>[][] c, int k, out int evals)
    {
        int n = 0; var o = db.Tables.Select(t => new List<Cand>[t.Cols.Count]).ToArray(); var jobs = db.Tables.SelectMany((t, i) => t.Cols.Select((_, x) => (t, i, x))).ToArray();
        Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(jobs, System.Collections.Concurrent.EnumerablePartitionerOptions.NoBuffering), Search.Four, z =>
        {
            var (t, i, x) = z; var l = Search.AloneCosts(t, x); long alone = c[i][x].Where(q => q.Alone).Min(q => q.Bytes);
            foreach (var q in c[i][x].Where(q => !q.Alone && q.Bytes <= alone).OrderBy(q => q.Bytes).Take(k)) { var p = q.P; if (p.R == R.Last && Eval.Of(t, p.A) is { } v && p.B.Kind == 0 && Search.Strict(t.Cols[x], Eval.Dense(v))) p = p with { R = R.Strict }; l.Add(new(p, q.Need, ColumnCoder.Size(t, x, p))); Interlocked.Increment(ref n); }
            o[i][x] = l;
        });
        evals = n; return o;
    }
    /// 選ぶときに見ていない行だけで、得が残るかを測る
    static void Holdout(Db db, TablePlan[] plan, List<Cand>[][] c, Dictionary<Table, int[]> picks, int m)
    {
        double inside = 0, outside = 0; long nIn = 0, nOut = 0; int used = 0, bad = 0, badBytes = 0; long badLoss = 0; var gate = new object(); var worst = new List<(long loss, string s)>();
        var jobs = db.Tables.SelectMany((t, i) => t.Cols.Select((_, x) => (t, i, x))).Where(z => z.t.Rows > m).ToArray();
        Parallel.ForEach(jobs, Search.Four, z =>
        {
            var (t, i, x) = z; var p = plan[i].Plans[x]; if (p.A.Kind == 0) return; var a = c[i][x].Where(q => q.Alone).MinBy(q => q.Bytes)!.P; var rows = picks[t]; var set = rows.ToHashSet(); var rest = Enumerable.Range(0, t.Rows).Where(r => !set.Contains(r)).ToArray();
            long i0 = ColumnCoder.Size(t, x, a, rows), i1 = ColumnCoder.Size(t, x, p, rows), o0 = ColumnCoder.Size(t, x, a, rest), o1 = ColumnCoder.Size(t, x, p, rest);
            lock (gate) { used++; inside += (i0 - i1) * 8.0; outside += (o0 - o1) * 8.0; nIn += rows.Length; nOut += rest.Length; if (o1 > o0) { bad++; badLoss += o1 - o0; if (o1 - o0 > badBytes) badBytes = (int)(o1 - o0); worst.Add((o1 - o0, $"{t.Name}.{t.Cols[x].Name} {p.Text(t, x)} 標本 {i0:N0}→{i1:N0}、残り {o0:N0}→{o1:N0}")); } }
        });
        Console.WriteLine($"    残りの行での確認: 関係を選んだ列 {used}。得は標本 {inside / Math.Max(1, nIn):F3} ビット/行、残り {outside / Math.Max(1, nOut):F3} ビット/行。残りで損になった列 {bad}(損の合計 {badLoss:N0}、最大 {badBytes:N0} バイト、残りの得の合計 {outside / 8:N0})"); foreach (var q in worst.OrderByDescending(q => q.loss).Take(3)) Console.WriteLine("      外れ: " + q.s);
    }

    // ---- 固定の塊ごとに書き方を変える ----
    sealed record Piece(Plan[] Menu, byte[] Choice, int Size);
    static Table With(Table t, int x) { var u = new Table { Name = t.Name, Rows = t.Rows, Group = t.Group, Cols = [.. t.Cols] }; var c = t.Cols[x]; u.Cols[x] = new Col { Name = c.Name, Fk = c.Fk, K = c.K, Mask = c.Mask, MaskOf = c.MaskOf, Numbers = c.Numbers, Words = c.Words, V = new int[t.Rows] }; return u; }
    static void Pieces<TC>(ref TC c, Table t, int x, Piece p, bool keep) where TC : struct, IContextCoder, allows ref struct
    {
        var state = new ColumnCoder?[p.Menu.Length]; var pick = new BitModel[64 * p.Menu.Length]; Array.Fill(pick, BitModel.Uniform); int last = 0;
        for (int b = 0; b < p.Choice.Length; b++) { int w = TC.IsDecoding ? 0 : p.Choice[b], got = 0; for (int i = 1; i >= 0; i--) got = got * 2 + c.Bit(w >> i & 1, ref pick[last * 4 + (i == 1 ? 0 : 1 + got)]); last = p.Choice[b] = (byte)got; if (!keep || state[got] is null) state[got] = new(t, x, p.Menu[got]); state[got]!.Part(ref c, b * p.Size, Math.Min(t.Rows, (b + 1) * p.Size)); }
    }
    static long PieceSize(Table t, int x, Piece p, bool keep) { var b = new Buf(); var e = new RangeEncoder<BufSink>(new BufSink(b)); Pieces(ref e, t, x, p, keep); e.Finish(); var u = With(t, x); var d = new RangeDecoder(b.B.AsSpan(0, b.N)); Pieces(ref d, u, x, p with { Choice = new byte[p.Choice.Length] }, keep); if (!u.Cols[x].V.AsSpan().SequenceEqual(t.Cols[x].V)) throw new Exception("塊の復号が違う"); return b.N; }
    public static void Block(Db db)
    {
        var c = All(db, true); var plan = Orders(db, c); int[] sizes = [1024, 4096, 16384]; var sum = new long[1 + sizes.Length * 3]; int cols = 0; var gate = new object(); var won = new List<(long, string)>(); var wins = new int[sizes.Length * 3];
        var jobs = db.Tables.SelectMany((t, i) => t.Cols.Select((_, x) => (t, i, x))).Where(z => z.t.Rows >= 16384 && plan[z.i].Plans[z.x].S != S.Const).ToArray();
        Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(jobs, System.Collections.Concurrent.EnumerablePartitionerOptions.NoBuffering), Search.Four, z =>
        {
            var (t, i, x) = z; int at = Array.IndexOf(plan[i].Order, x); uint done = 0; for (int k = 0; k < at; k++) done |= 1u << plan[i].Order[k]; var ok = c[i][x].Where(q => (q.Need & ~done) == 0 && q.P.S != S.Fixed).OrderBy(q => q.Bytes).ToArray();
            var menu = new List<Plan> { ok[0].P }; foreach (var q in ok) if (menu.Count < 4 && menu.All(p => p.R != q.P.R || p.S != q.P.S && p.R == R.None || p.A != q.P.A && p.B != q.P.B && menu.Count(e => e.R == q.P.R) < 2)) menu.Add(q.P); while (menu.Count < 4) menu.Add(menu[0]);
            var got = new long[sum.Length]; got[0] = ColumnCoder.Size(t, x, plan[i].Plans[x]);
            for (int s = 0; s < sizes.Length; s++)
            {
                int n = (t.Rows + sizes[s] - 1) / sizes[s]; var fresh = new long[4, n]; var kept = new double[4, n];
                for (int m = 0; m < 4; m++) { var one = new ColumnCoder(t, x, menu[m]); double before = 0; var cost = new CostCoder(); for (int b = 0; b < n; b++) { int f = b * sizes[s], e = Math.Min(t.Rows, f + sizes[s]); one.Part(ref cost, f, e); kept[m, b] = cost.Bits - before; before = cost.Bits; var fr = new CostCoder(); new ColumnCoder(t, x, menu[m]).Part(ref fr, f, e); fresh[m, b] = (long)(fr.Bits); } }
                byte[] Min(Func<int, int, double> f) => [.. Enumerable.Range(0, n).Select(b => (byte)Enumerable.Range(0, 4).MinBy(m => f(m, b)))]; double[] all = [.. Enumerable.Range(0, 4).Select(m => Enumerable.Range(0, n).Sum(b => (double)fresh[m, b]))]; byte fixedOne = (byte)Array.IndexOf(all, all.Min());
                got[1 + s * 3] = PieceSize(t, x, new([.. menu], [.. Enumerable.Repeat(fixedOne, n)], sizes[s]), false); got[2 + s * 3] = PieceSize(t, x, new([.. menu], Min((m, b) => fresh[m, b]), sizes[s]), false); got[3 + s * 3] = PieceSize(t, x, new([.. menu], Min((m, b) => kept[m, b]), sizes[s]), true);
            }
            lock (gate) { cols++; for (int k = 0; k < sum.Length; k++) sum[k] += got[k]; for (int k = 1; k < sum.Length; k++) if (got[k] < got[0]) wins[k - 1]++; long b = got.Skip(1).Min(); if (b < got[0]) won.Add((got[0] - b, $"{t.Name}.{t.Cols[x].Name} {got[0]:N0} → {b:N0} (塊 {sizes[(Array.IndexOf(got, b, 1) - 1) / 3]})")); }
        });
        Console.WriteLine($"塊ごとの切り替え({cols} 列、16,384 行以上の表。選択の印を含み、復号で確認)。表全体で 1 つの書き方 {sum[0]:N0} バイト");
        for (int s = 0; s < sizes.Length; s++) Console.WriteLine($"  塊 {sizes[s],6} 行: 毎回まっさら・同じ書き方 {sum[1 + s * 3],10:N0} / まっさら・塊ごとに選ぶ {sum[2 + s * 3],10:N0} (勝った列 {wins[1 + s * 3]}) / 学習を続け・塊ごとに選ぶ {sum[3 + s * 3],10:N0} ({(double)sum[3 + s * 3] / sum[0] - 1:P2}、勝った列 {wins[2 + s * 3]})");
        long keep = won.Sum(q => q.Item1); Console.WriteLine($"  列ごとに一番よい塊だけ使うと {sum[0] - keep:N0} ({-(double)keep / sum[0]:P2})。得の大きい列:"); foreach (var q in won.OrderByDescending(q => q.Item1).Take(8)) Console.WriteLine("    " + q.Item2);
    }

    // ---- 別の DB で選んだ書き方を使う ----
    public static void Cross(Db db, Db other)
    {
        var c = All(db); var o = All(other); var from = Orders(other, o); int moved = 0, lost = 0; var give = db.Tables.Select((t, i) => c[i].Select(l => l.Where(q => q.Alone).ToList()).ToArray()).ToArray(); var safe = give.Select(g => g.Select(l => l.ToList()).ToArray()).ToArray();
        for (int i = 0; i < db.Tables.Count; i++)
        {
            var t = db.Tables[i]; int j = other.Tables.FindIndex(u => u.Name == t.Name); if (j < 0) continue; var u = other.Tables[j]; int Find(Table a, Table b, int k) => k < 0 ? k : b.Cols.FindIndex(q => q.Name == a.Cols[k].Name);
            Src Move(Src s) { if (s.Kind is not (1 or 2 or 7)) return s; int a = Find(u, t, s.A); if (a < 0) return new(255); int b = 0, z = 0; if (s.Kind is 2 or 7) { b = Find(u.Cols[s.A].Fk!, t.Cols[a].Fk!, s.B); if (b < 0) return new(255); } if (s.Kind == 7) { z = Find(u.Cols[s.A].Fk!.Cols[s.B].Fk!, t.Cols[a].Fk!.Cols[b].Fk!, s.C); if (z < 0) return new(255); } return new(s.Kind, a, b, z); }
            for (int x = 0; x < t.Cols.Count; x++)
            {
                int y = u.Cols.FindIndex(q => q.Name == t.Cols[x].Name); if (y < 0 || give[i][x][0].P.S == S.Const) continue; var p = from[j].Plans[y]; if (p.A.Kind == 0 && p.S < S.NarrowEven) continue;
                var a = Move(p.A); var b = Move(p.B); if (a.Kind == 255 || b.Kind == 255) { lost++; continue; }
                var path = p.Path; if (p.S >= S.NarrowEven) { var row = Move(path.Row); var fu = u.Cols[y].Fk!; var ft = t.Cols[x].Fk!; int d = Find(fu, ft, path.D), e = path.E < 0 ? -1 : Find(fu.Cols[path.D].Fk!, ft.Cols[d].Fk!, path.E); path = new(d, e, row, false); path = path with { Exact = Search.Narrow(t, x, 0).Any(f => f.P.D == d && f.P.E == e && f.P.Row == row && f.P.Exact) }; }
                p = p with { A = a, B = b, Path = path, S = p.S is S.Const or S.Fixed ? S.Freq : p.S }; if (t.Cols[x].Domain == 0 && p.S is S.Freq or S.Runs && t.Cols[x].Domain == 0) p = p with { S = S.Int };
                if (p.R == R.Diff) p = p with { Sign = Search.Sign(t, x, a) }; if (p.R == R.Strict && !Search.Strict(t.Cols[x], Eval.Dense(Eval.Of(t, a)!))) p = p with { R = R.Last };
                uint need = (t.Cols[x].Mask >= 0 ? 1u << t.Cols[x].Mask : 0) | Search.Need(t, a) | Search.Need(t, b) | (p.S >= S.NarrowEven ? Search.Need(t, path.Row) : 0); long size = ColumnCoder.Size(t, x, p); moved++; safe[i][x].Add(new(p, need, size)); give[i][x] = [new(p, need, size)];
            }
        }
        long lists = Whole.Lists(db); long alone = Real(db, [.. db.Tables.Select((t, i) => Search.Alone(t, c[i]))]) - lists, own = Real(db, Orders(db, c)) - lists, use = Real(db, Orders(db, give)) - lists, guard = Real(db, Orders(db, safe)) - lists;
        Console.WriteLine($"{other.Name} で選んだ書き方を {db.Name} に使う(実物、復号で確認): 単独 {alone:N0}、自分で選ぶ {own:N0}、よそのものをそのまま {use:N0}(得の {100.0 * (alone - use) / (alone - own):F1}%)、よそのものと単独の小さいほう {guard:N0}({100.0 * (alone - guard) / (alone - own):F1}%)。移した列 {moved}、移せない列 {lost}");
    }
}
