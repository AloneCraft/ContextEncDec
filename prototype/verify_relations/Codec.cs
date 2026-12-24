using System.Numerics; using System.Runtime.CompilerServices; using System.Runtime.InteropServices;
namespace ContextEncDec;

public enum S : byte { Even, Fixed, Freq, Runs, Asc, Int, Delta, Const, NarrowEven, NarrowFreq }
public enum R : byte { None, Strict, Last, Split, Ppm, Diff, LastDiff }
/// 文脈の源。Kind 1=同じ行の列 A、2=列 A が指す親の列 B、3=前の行の自分、4=前の兄弟の自分、5=兄弟の中の位置、6=行の番号、7=A の親の B の親の C
public readonly record struct Src(byte Kind, int A = 0, int B = 0, int C = 0)
{
    public string Text(Table t) => Kind switch { 0 => "なし", 1 => t.Cols[A].Name, 2 => t.Cols[A].Name + "→" + t.Cols[A].Fk!.Cols[B].Name, 3 => "前の行", 4 => "前の兄弟", 5 => "兄弟の位置", 6 => "行番号", 7 => t.Cols[A].Name + "→" + t.Cols[A].Fk!.Cols[B].Name + "→" + t.Cols[A].Fk!.Cols[B].Fk!.Cols[C].Name, _ => "?" };
}
/// 候補の絞り込み: 親の列 D(E があれば、さらにその親の列 E)が、行の側の値 Row と同じ
public readonly record struct Path(int D, int E, Src Row, bool Exact)
{
    public string Text(Table t, int x) { var u = t.Cols[x].Fk!; return u.Cols[D].Name + (E >= 0 ? "→" + u.Cols[D].Fk!.Cols[E].Name : "") + "=" + Row.Text(t) + (Exact ? "" : "(例外あり)"); }
}
public readonly record struct Plan(S S, R R = R.None, Src A = default, Src B = default, byte Sign = 0, int Value = 0, Path Path = default)
{
    public string Text(Table t, int x) => S + (S >= S.NarrowEven ? "[" + Path.Text(t, x) + "]" : "") + (R == R.None ? "" : " + " + R + "(" + (A.Kind == 0 ? "文脈なし" : A.Text(t)) + (B.Kind > 0 ? ", " + B.Text(t) : "") + ")" + (R == R.Diff ? "符号" + Sign : ""));
}

public struct CountSink : IWordSink { public long Bytes; public void WriteWord(uint v) => Bytes += 4; public void WriteTail(ulong t, int n) => Bytes += n; }
public sealed class Buf { public byte[] B = new byte[1 << 16]; public int N; public void Add(byte x) { if (N == B.Length) Array.Resize(ref B, N * 2); B[N++] = x; } }
public struct BufSink(Buf b) : IWordSink { public void WriteWord(uint v) { b.Add((byte)(v >> 24)); b.Add((byte)(v >> 16)); b.Add((byte)(v >> 8)); b.Add((byte)v); } public void WriteTail(ulong t, int n) { for (int i = 0; i < n; i++) b.Add((byte)(t >> 56 - 8 * i)); } }

public sealed class IntM
{
    Cdf16[] _len; readonly Cdf16[] _top = new Cdf16[65];
    public IntM(int contexts = 1) { _len = new Cdf16[contexts * 5]; Array.Fill(_len, Cdf16.Uniform()); for (int l = 0; l <= 64; l++) _top[l] = Cdf16.Uniform(1 << Math.Clamp(l - 1, 0, 4)); }
    public ulong Code<TC>(ref TC c, ulong v, int x = 0) where TC : struct, IContextCoder, allows ref struct
    {
        if (x * 5 >= _len.Length) { int o = _len.Length; Array.Resize(ref _len, Math.Max(o * 2, (x + 1) * 5)); _len.AsSpan(o).Fill(Cdf16.Uniform()); }
        int bits = 64 - BitOperations.LeadingZeroCount(v), len = 0, step = 0, s;
        do { s = c.Symbol(Math.Min(bits - len, 15), ref _len[x * 5 + step]); len += s; step++; } while (s == 15 && step < 5);
        if (len <= 1) return (ulong)len; if (len > 64) throw new InvalidDataException();
        int rest = len - 1, head = Math.Min(rest, 4); rest -= head; ulong y = 1ul << head | (uint)c.Symbol((int)(v >> rest) & (1 << head) - 1, ref _top[len]);
        while (rest > 0) { int n = Math.Min(rest, 16); rest -= n; y = y << n | c.Raw((uint)(v >> rest) & (1u << n) - 1, n); }
        return y;
    }
    public long Signed<TC>(ref TC c, long v, int x = 0) where TC : struct, IContextCoder, allows ref struct { ulong z = Code(ref c, (ulong)(v << 1 ^ v >> 63), x); return (long)(z >> 1) ^ -(long)(z & 1); }
}

/// 2 進木。文脈があれば、文脈と節の組をハッシュで 1 つの表に置く
public sealed class TreeM(int slotsLog2)
{
    readonly BitModel[] _t = New(1 << slotsLog2); static BitModel[] New(int n) { var a = new BitModel[n]; Array.Fill(a, BitModel.Uniform); return a; }
    public int Code<TC>(ref TC c, int v, int count, int ctx = -1) where TC : struct, IContextCoder, allows ref struct
    {
        if (count <= 1) return 0;
        int bits = 32 - BitOperations.LeadingZeroCount((uint)(count - 1)), low = Math.Max(0, bits - 16), p = 0;
        for (int at = bits - 1; at >= low; at--)
        {
            if ((long)(p * 2 + 1) << at >= count) { p <<= 1; continue; }
            int node = (1 << bits - 1 - at) + p; int i = ctx < 0 ? node : (int)(((ulong)(uint)ctx * 0x9E3779B97F4A7C15ul ^ (ulong)node * 0xC2B2AE3D27D4EB4Ful) * 0xD6E8FEB86659FD93ul >> 64 - slotsLog2);
            p = p << 1 | c.Bit(v >> at & 1, ref _t[i]);
        }
        if (low == 0) return p; int from = p << low; return from + (int)c.Uniform((uint)(v - from), (uint)Math.Min(1L << low, count - from));
    }
    public static int Log(int count, bool split) => split ? 20 : Math.Clamp(33 - BitOperations.LeadingZeroCount((uint)Math.Max(count - 1, 1)), 1, 17);
}

public static class Eval
{
    /// 源の値。3 と 4 は書きながら決まるので null
    public static int[]? Of(Table t, Src s)
    {
        switch (s.Kind)
        {
            case 0: return new int[t.Rows];
            case 1: return t.Cols[s.A].V;
            case 2: { var f = t.Cols[s.A]; return Through(f.V, f.Fk!.Cols[s.B].V); }
            case 7: { var f = t.Cols[s.A]; var g = f.Fk!.Cols[s.B]; return Through(Through(f.V, g.V), g.Fk!.Cols[s.C].V); }
            case 5: { var g = t.Cols[t.Group].V; var o = new int[t.Rows]; for (int r = 1; r < o.Length; r++) o[r] = g[r] == g[r - 1] ? Math.Min(o[r - 1] + 1, 255) : 0; return o; }
            case 6: { var o = new int[t.Rows]; for (int r = 0; r < o.Length; r++) o[r] = r; return o; }
            default: return null;
        }
    }
    public static int[] Through(int[] f, int[] v) { var o = new int[f.Length]; for (int i = 0; i < o.Length; i++) o[i] = (uint)f[i] < (uint)v.Length ? v[f[i]] : -1; return o; }
    public static int[] Dense(int[] a) { var d = new Dictionary<int, int>(); var o = new int[a.Length]; for (int i = 0; i < o.Length; i++) { ref int x = ref CollectionsMarshal.GetValueRefOrAddDefault(d, a[i], out bool e); if (!e) x = d.Count - 1; o[i] = x; } return o; }
    public static int[]? RawNumbers(Table t, Src s) => s.Kind switch { 1 => t.Cols[s.A].Numbers, 2 => t.Cols[s.A].Fk!.Cols[s.B].Numbers, _ => null };
    public static int[]? Raw(Table t, Src s) { var v = Of(t, s); var n = RawNumbers(t, s); if (v is null || n is null) return v; var o = new int[v.Length]; for (int i = 0; i < o.Length; i++) o[i] = v[i] < 0 ? -1 : n[v[i]]; return o; }
    public static int[] Target(Table u, Path p) { var d = u.Cols[p.D]; return p.E < 0 ? d.V : Through(d.V, d.Fk!.Cols[p.E].V); }
}

/// 候補の組。親の列の値ごとに、親の行を並べたもの
public sealed class Groups
{
    public int[] Start, Items, Rank; public int[] Key;
    public Groups(int[] key) { Key = key; int m = key.Length == 0 ? 0 : key.Max() + 1; Start = new int[m + 2]; foreach (int k in key) if (k >= 0) Start[k + 1]++; for (int i = 1; i < Start.Length; i++) Start[i] += Start[i - 1]; Items = new int[key.Length]; Rank = new int[key.Length]; var at = (int[])Start.Clone(); for (int r = 0; r < key.Length; r++) if (key[r] >= 0) { Rank[r] = at[key[r]] - Start[key[r]]; Items[at[key[r]]++] = r; } }
    public int Count(int k) => k < 0 || k + 1 >= Start.Length ? 0 : Start[k + 1] - Start[k];
}

public sealed class ColumnCoder
{
    readonly Table _t; readonly Col _x; readonly Plan _p; readonly int[]? _mask, _group; readonly int _n; readonly int[] _v;
    readonly int[]? _ctx, _ctxB, _diff, _row; readonly Dictionary<long, int>? _online; readonly Groups? _g; readonly Dictionary<int, int>? _index;
    readonly TreeM? _tree, _split, _inside; readonly IntM? _int; readonly IntM? _rel; readonly BitModel[] _hit = new BitModel[512]; readonly Cdf16[] _move = new Cdf16[3]; Fenwick? _fix;
    int _prev = -1, _last = 2, _lastHit; Node?[] _nodes = []; int[] _known = [];
    struct Tag; sealed class Node { public int D, N; public int[] Sym = new int[2], Cnt = new int[2]; public bool Missed; }

    /// pre: 探すときに使い回す、番号に直した文脈
    public ColumnCoder(Table t, int x, Plan p, int[]? pre = null, Groups? groups = null)
    {
        _ = default(Tag); _t = t; _x = t.Cols[x]; _p = p; _v = _x.V; _n = _x.Domain; _mask = _x.Mask >= 0 ? t.Cols[_x.Mask].V : null; _group = t.Group >= 0 ? t.Cols[t.Group].V : null;
        Array.Fill(_hit, BitModel.Uniform); Array.Fill(_move, Cdf16.Uniform(3));
        if (p.R is not (R.None or R.Diff))
        {
            if (pre is not null) _ctx = pre;
            else
            {
                var a = Eval.Of(t, p.A); var b = p.B.Kind > 0 ? Eval.Of(t, p.B) : null; bool two = p.B.Kind > 0;
                if (a is not null && !two) _ctx = Eval.Dense(a); else { _ctx = a; _ctxB = b; _online = []; }
            }
        }
        if (p.R == R.Diff) _diff = Eval.Raw(t, p.A);
        if (p.R == R.Diff && _x.Numbers is not null) { _index = []; for (int i = 0; i < _x.Numbers.Length; i++) _index[_x.Numbers[i]] = i; }
        if (p.S >= S.NarrowEven) { _g = groups ?? new Groups(Eval.Target(_x.Fk!, p.Path)); _row = Eval.Of(t, p.Path.Row); }
        if (p.S is S.Freq or S.Runs or S.NarrowFreq or S.NarrowEven) _tree = new(TreeM.Log(_n, false));
        if (p.S == S.NarrowFreq) _inside = new(TreeM.Log(_n, false));
        if (p.R == R.Split && p.S is not (S.Int or S.Delta)) _split = new(TreeM.Log(_n, true));
        if (p.S is S.Int or S.Delta or S.Asc) _int = new(); if (p.R is R.Diff or R.LastDiff) _rel = new();
    }
    public static bool Has(int[]? mask, int r) => mask is null || mask[r] != 0;
    int Context(int r)
    {
        if (_online is null) return _ctx![r];
        long a = _p.A.Kind is 3 or 4 ? Self(_p.A.Kind, r) : _ctx![r], b = _p.B.Kind is 0 ? 0 : _p.B.Kind is 3 or 4 ? Self(_p.B.Kind, r) : _ctxB![r];
        ref int d = ref CollectionsMarshal.GetValueRefOrAddDefault(_online, (a + 5) << 32 | (uint)(b + 5), out bool e); if (!e) d = _online.Count - 1; return d;
    }
    int Self(int kind, int r) => r == 0 ? -3 : kind == 4 && _group![r] != _group[r - 1] ? -2 : _v[r - 1];
    [MethodImpl(MethodImplOptions.AggressiveInlining)] bool Flag<TC>(ref TC c, bool v, int i) where TC : struct, IContextCoder, allows ref struct => c.Bit(v ? 1 : 0, ref _hit[i]) != 0;

    public void Code<TC>(ref TC c, int[]? rows = null) where TC : struct, IContextCoder, allows ref struct
    {
        if (_p.S == S.Fixed)
        {
            var n = new int[_n]; if (!TC.IsDecoding) { if (rows is null) { foreach (int y in _v) if (y >= 0) n[y]++; } else foreach (int r in rows) if (_v[r] >= 0) n[_v[r]]++; }
            var m = new IntM(); for (int i = 0; i < _n; i++) n[i] = (int)m.Code(ref c, (ulong)n[i]); _fix = new(n);
        }
        Start(); int total = rows?.Length ?? _t.Rows;
        for (int i = 0; i < total; i++)
        {
            int r = rows is null ? i : rows[i]; if (!Has(_mask, r)) { if (TC.IsDecoding) _v[r] = -1; continue; }
            int v = TC.IsDecoding ? 0 : _v[r], y = One(ref c, v, r); _prev = y; if (TC.IsDecoding) _v[r] = y; else if (y != v) throw new Exception("書いた値と戻り値が違う");
        }
    }
    bool _started; void Start() { if (_started) return; _started = true; if (_p.R is R.Ppm) _nodes = new Node?[1024]; if (_p.R is R.Strict or R.Last or R.LastDiff) { _known = new int[1024]; Array.Fill(_known, -1); } }
    /// 行 from から to の手前まで。状態は前の呼出しから続ける
    public void Part<TC>(ref TC c, int from, int to) where TC : struct, IContextCoder, allows ref struct
    {
        Start(); _prev = -1; for (int r = from - 1; r >= 0; r--) if (_v[r] >= 0) { _prev = _v[r]; break; }
        for (int r = from; r < to; r++) { if (!Has(_mask, r)) { if (TC.IsDecoding) _v[r] = -1; continue; } int y = One(ref c, TC.IsDecoding ? 0 : _v[r], r); _prev = y; if (TC.IsDecoding) _v[r] = y; }
    }
    int One<TC>(ref TC c, int v, int r) where TC : struct, IContextCoder, allows ref struct
    {
        switch (_p.R)
        {
            case R.None: return Single(ref c, v, r);
            case R.Diff:
            {
                long d = TC.IsDecoding ? 0 : (_x.Numbers is null ? v : _x.Numbers[v]) - (long)_diff![r];
                d = _p.Sign switch { 0 => _rel!.Signed(ref c, d, _lastHit), 1 => (long)_rel!.Code(ref c, (ulong)d, _lastHit), _ => -(long)_rel!.Code(ref c, (ulong)-d, _lastHit) }; _lastHit = d == 0 ? 0 : d == 1 ? 1 : 2;
                int y = (int)(_diff![r] + d); return _index is null ? y : _index[y];
            }
        }
        int x = Context(r);
        switch (_p.R)
        {
            case R.Strict: { Room(ref _known, x); if (_known[x] >= 0) return _known[x]; return _known[x] = Single(ref c, v, r); }
            case R.Last:
            {
                Room(ref _known, x); int k = _known[x]; if (k < 0) return _known[x] = Single(ref c, v, r);
                bool hit = Flag(ref c, v == k, _lastHit & 15); _lastHit = _lastHit << 1 | (hit ? 1 : 0); if (hit) return k; return _known[x] = Single(ref c, v, r);
            }
            case R.LastDiff: { Room(ref _known, x); int k = _known[x]; if (k < 0) return _known[x] = Single(ref c, v, r); long d = _rel!.Signed(ref c, (long)v - k, _lastHit); _lastHit = d == 0 ? 0 : d == 1 ? 1 : 2; return _known[x] = (int)(k + d); }
            case R.Split:
                if (_split is not null) return _split.Code(ref c, v, _n, x);
                if (_p.S == S.Int) return (int)_int!.Code(ref c, (ulong)v, x);
                return Math.Max(_prev, 0) + (int)_int!.Signed(ref c, v - Math.Max(_prev, 0), x);
            default:
            {
                if (x >= _nodes.Length) Array.Resize(ref _nodes, Math.Max(x + 1, _nodes.Length * 2)); var n = _nodes[x]; if (n is null) { n = _nodes[x] = new(); int y = Single(ref c, v, r); Add(n, y); return y; }
                int at = -1; if (!TC.IsDecoding) at = Array.IndexOf(n.Sym, v, 0, n.D);
                bool hit = Flag(ref c, at >= 0, Math.Min(n.D, 7) * 16 + Math.Min(BitOperations.Log2((uint)n.N), 7) * 2 + (n.Missed ? 1 : 0)); n.Missed = !hit;
                if (!hit) { int y = Single(ref c, v, r); Add(n, y); return y; }
                if (n.D > 1)
                {
                    int from = 0; if (TC.IsDecoding) { int q = (int)c.Target((uint)n.N); at = 0; while (from + n.Cnt[at] <= q) from += n.Cnt[at++]; } else for (int i = 0; i < at; i++) from += n.Cnt[i];
                    c.Interval((uint)from, (uint)n.Cnt[at], (uint)n.N);
                }
                else at = 0;
                n.Cnt[at]++; n.N++; if (n.N > 4096) { n.N = 0; for (int i = 0; i < n.D; i++) n.N += n.Cnt[i] = (n.Cnt[i] + 1) / 2; }
                int s = n.Sym[at]; if (at > 0 && n.Cnt[at] > n.Cnt[at - 1]) { (n.Sym[at], n.Sym[at - 1]) = (n.Sym[at - 1], n.Sym[at]); (n.Cnt[at], n.Cnt[at - 1]) = (n.Cnt[at - 1], n.Cnt[at]); }
                return s;
            }
        }
    }
    static void Add(Node n, int y) { if (n.D >= 256) return; for (int i = 0; i < n.D; i++) if (n.Sym[i] == y) return; if (n.D == n.Sym.Length) { Array.Resize(ref n.Sym, n.D * 2); Array.Resize(ref n.Cnt, n.D * 2); } n.Sym[n.D] = y; n.Cnt[n.D++] = 1; n.N++; }
    static void Room(ref int[] a, int x) { if (x < a.Length) return; int o = a.Length; Array.Resize(ref a, Math.Max(x + 1, o * 2)); a.AsSpan(o).Fill(-1); }

    int Single<TC>(ref TC c, int v, int r) where TC : struct, IContextCoder, allows ref struct
    {
        switch (_p.S)
        {
            case S.Even: return (int)c.Uniform((uint)v, (uint)_n);
            case S.Fixed: return c.Counted(v, _fix!);
            case S.Freq: return _tree!.Code(ref c, v, _n);
            case S.Runs: { int m = c.Symbol(v == _prev ? 0 : v == _prev + 1 ? 1 : 2, ref _move[_last]); _last = m; return m < 2 ? _prev + m : _tree!.Code(ref c, v, _n); }
            case S.Asc: { int from = Math.Max(_prev, 0); int d = (int)_int!.Code(ref c, (ulong)(v - from), _last); _last = Math.Min(d, 2); return from + d; }
            case S.Int: return (int)_int!.Code(ref c, (ulong)v);
            case S.Delta: { int from = Math.Max(_prev, 0); long d = _int!.Signed(ref c, (long)v - from, _last); _last = d == 0 ? 0 : d == 1 ? 1 : 2; return (int)(from + d); }
            case S.Const: return _p.Value;
            default:
            {
                int k = _row![r], n = _g!.Count(k);
                if (!_p.Path.Exact) { if (n == 0) return _tree!.Code(ref c, v, _n); bool inside = Flag(ref c, !TC.IsDecoding && _g.Key[v] == k, 256 + (_last & 7)); _last = _last << 1 | (inside ? 1 : 0); if (!inside) return _tree!.Code(ref c, v, _n); }
                if (n == 0) throw new InvalidDataException("候補がない");
                int at = TC.IsDecoding ? 0 : _g.Rank[v]; return _g.Items[_g.Start[k] + (_p.S == S.NarrowEven ? (int)c.Uniform((uint)at, (uint)n) : _inside!.Code(ref c, at, n))];
            }
        }
    }
    public static long Size(Table t, int x, Plan p, int[]? rows = null, int[]? pre = null, Groups? g = null)
    {
        var e = new RangeEncoder<CountSink>(default); new ColumnCoder(t, x, p, pre, g).Code(ref e, rows); e.Finish(); return e.Sink.Bytes;
    }
}

/// 値の一覧。並べてから、共通の先頭を省いて書く
public sealed class ListCoder
{
    readonly IntM _a = new(), _b = new(); readonly Cdf16[] _hi = New(256), _lo = New(4096); static Cdf16[] New(int n) { var a = new Cdf16[n]; Array.Fill(a, Cdf16.Uniform()); return a; }
    public void Code<TC>(ref TC c, Col x) where TC : struct, IContextCoder, allows ref struct
    {
        if (x.Numbers is not null) { long p = -1; for (int i = 0; i < x.Numbers.Length; i++) { p += 1 + (long)_a.Code(ref c, TC.IsDecoding ? 0 : (ulong)(x.Numbers[i] - p - 1)); x.Numbers[i] = (int)p; } return; }
        if (x.Words is null) return; byte[] last = [];
        for (int i = 0; i < x.Words.Length; i++)
        {
            var w = TC.IsDecoding ? [] : x.Words[i]; int same = TC.IsDecoding ? 0 : w.AsSpan().CommonPrefixLength(last); same = (int)_a.Code(ref c, (ulong)same); int rest = (int)_b.Code(ref c, (ulong)(w.Length - same));
            if (TC.IsDecoding) { w = new byte[same + rest]; last.AsSpan(0, same).CopyTo(w); } int prev = same == 0 ? 0 : w[same - 1];
            for (int j = same; j < w.Length; j++) { int h = c.Symbol(w[j] >> 4, ref _hi[prev]); int b = h << 4 | c.Symbol(w[j] & 15, ref _lo[prev * 16 + h]); w[j] = (byte)b; prev = b; }
            last = x.Words[i] = w;
        }
    }
    public static long Size(Col x) { var e = new RangeEncoder<CountSink>(default); new ListCoder().Code(ref e, x); e.Finish(); return e.Sink.Bytes; }
}

public sealed class TablePlan { public int[] Order = []; public Plan[] Plans = []; }
/// DB 全体を 1 本に書く。見出しに、件数、書く順、列ごとの選択を書く
public static class Whole
{
    public static byte[] Encode(Db d, TablePlan[] p) { var b = new Buf(); var e = new RangeEncoder<BufSink>(new BufSink(b)); Code(ref e, d, p); e.Finish(); return b.B[..b.N]; }
    public static void Check(byte[] b, Db d)
    {
        var o = d.Empty(); var x = new RangeDecoder(b); Code(ref x, o, [.. d.Tables.Select(t => new TablePlan { Order = new int[t.Cols.Count], Plans = new Plan[t.Cols.Count] })]); if (x.Finish() != b.Length) throw new Exception("長さが違う");
        for (int i = 0; i < d.Tables.Count; i++) for (int j = 0; j < d.Tables[i].Cols.Count; j++)
        {
            Col a = d.Tables[i].Cols[j], q = o.Tables[i].Cols[j]; if (!a.V.AsSpan().SequenceEqual(q.V)) throw new Exception("復号が違う " + d.Tables[i].Name + "." + a.Name);
            if (a.Numbers is not null && !a.Numbers.AsSpan().SequenceEqual(q.Numbers)) throw new Exception("数の一覧が違う"); if (a.Words is not null) for (int k = 0; k < a.Words.Length; k++) if (!a.Words[k].AsSpan().SequenceEqual(q.Words![k])) throw new Exception("一覧が違う");
        }
    }
    static void Same(bool ok) { if (!ok) throw new InvalidDataException("見出しが違う"); }
    public static void Code<TC>(ref TC c, Db d, TablePlan[] plans, bool lists = true) where TC : struct, IContextCoder, allows ref struct
    {
        var head = new IntM(); static int U<TC2>(ref TC2 c, int v, int n) where TC2 : struct, IContextCoder, allows ref struct => (int)c.Uniform((uint)v, (uint)n);
        Src Source(ref TC c, Src s, int cols) { var k = (byte)U(ref c, s.Kind, 8); int a = 0, b = 0, z = 0; if (k is 1 or 2 or 7) a = U(ref c, s.A, cols); if (k is 2 or 7) b = U(ref c, s.B, 64); if (k == 7) z = U(ref c, s.C, 64); return new(k, a, b, z); }
        for (int i = 0; i < d.Tables.Count; i++)
        {
            var t = d.Tables[i]; var p = plans[i]; int n = t.Cols.Count; Same((int)head.Code(ref c, (ulong)t.Rows) == t.Rows && (int)head.Code(ref c, (ulong)(t.Group + 1)) == t.Group + 1);
            for (int at = 0; at < n; at++)
            {
                int x = p.Order[at] = U(ref c, p.Order[at], n); var col = t.Cols[x]; if (col.Fk is null) Same((int)head.Code(ref c, (ulong)col.K) == col.K);
                var q = p.Plans[x]; var s = (S)U(ref c, (int)q.S, 10); var r = (R)U(ref c, (int)q.R, 7); var a = r == R.None ? default : Source(ref c, q.A, n); var b = r is R.None or R.Diff ? default : Source(ref c, q.B, n); var sign = r == R.Diff ? (byte)U(ref c, q.Sign, 3) : (byte)0; int value = s == S.Const ? (int)head.Code(ref c, (ulong)q.Value) : 0;
                Path path = default; if (s >= S.NarrowEven) path = new(U(ref c, q.Path.D, 64), U(ref c, q.Path.E + 1, 64) - 1, Source(ref c, q.Path.Row, n), U(ref c, q.Path.Exact ? 1 : 0, 2) == 1);
                p.Plans[x] = q = new(s, r, a, b, sign, value, path); if (lists) new ListCoder().Code(ref c, col); new ColumnCoder(t, x, q).Code(ref c);
            }
        }
    }
    public static long Lists(Db d) => d.Tables.Sum(t => t.Cols.Sum(ListCoder.Size));
}
