using System.Numerics;
namespace ContextEncDec;

/// 1 回目に数えたもの(順序を見ない)。書く側だけが持つ。
public sealed class Facts
{
    public const int Cap = 65536;
    public int N; public long Min, Max; public ulong G = 1, R; public bool Unique, Overflow;
    public ulong[] Keys = []; public int[] Counts = [];          // 正規化した値の一覧(小さい順)と回数。Overflow なら Misra-Gries の近似
    public ulong[] Sample = [];                                  // 4096 個の無作為標本(貯水池法)
    public static ulong Gcd(ulong a, ulong b) { while (b != 0) (a, b) = (b, a % b); return a; }
    public static Facts Scan(long[] v, bool unique)
    {
        var f = new Facts { N = v.Length, Unique = unique, Min = long.MaxValue, Max = long.MinValue }; ulong g = 0; long first = v[0];
        int cap = unique ? int.MaxValue : Cap; var d = new Dictionary<long, int>(); var rnd = new Random(1); var s = new List<long>();
        foreach (long x in v)
        {
            if (x < f.Min) f.Min = x; if (x > f.Max) f.Max = x;
            if (g != 1) g = Gcd(g, x >= first ? (ulong)(x - first) : (ulong)(first - x));
            if (d.TryGetValue(x, out int c)) d[x] = c + 1; else if (d.Count < cap) d[x] = 1;
            else { f.Overflow = true; foreach (var k in d.Keys.ToArray()) if (--d[k] == 0) d.Remove(k); }
        }
        for (int i = 0; i < v.Length; i++) if (s.Count < 4096) s.Add(v[i]); else { int j = rnd.Next(i + 1); if (j < 4096) s[j] = v[i]; }
        if ((ulong)(f.Max - f.Min) >= 1UL << 62) g = 1; f.G = g == 0 ? 1 : g; f.R = (ulong)(f.Max - f.Min) / f.G;
        var o = d.Select(p => (k: f.Norm(p.Key), p.Value)).OrderBy(p => p.k).ToArray(); f.Keys = [.. o.Select(p => p.k)]; f.Counts = [.. o.Select(p => p.Value)];
        f.Sample = [.. s.Select(f.Norm)]; rnd.Shuffle(f.Sample); return f;   // 貯水池法は元の順を残すので、必ず混ぜる
    }
    public ulong Norm(long x) => (ulong)(x - Min) / G;
    public int Index(ulong x) => Array.BinarySearch(Keys, x);
}
/// 順序を見て決める一覧(差の一覧、外れ値の境、よく出る値の一覧)
public sealed class Extra { public ulong[] Frequent = []; public long[] Deltas = []; public ulong Lo, Hi; public bool EscUniform; }

public abstract class Way : ContextModel<long[]>
{
    protected static ulong Mag(long d) => d < 0 ? unchecked(0UL - (ulong)d) : (ulong)d;
    protected static long Signed(ulong a, bool neg) { if (a > 1UL << 63 || a == 1UL << 63 && !neg) throw new InvalidDataException("差が範囲外です。"); return neg ? unchecked((long)(0UL - a)) : (long)a; }
    public int N; public Facts? F; public Extra? E; protected readonly IntModel H; public abstract int Id { get; } public virtual bool Normalized => true;
    protected ulong G = 1; protected long Min;
    protected Way() { H = Integer(3); }
    public abstract void Start<TC>(ref TC c) where TC : struct, IContextCoder, allows ref struct;
    public abstract ulong Row<TC>(ref TC c, ulong x) where TC : struct, IContextCoder, allows ref struct;
    public virtual void Block<TC>(ref TC c, ulong[] x, int from, int to) where TC : struct, IContextCoder, allows ref struct { for (int i = from; i < to; i++) x[i] = Row(ref c, x[i]); }
    public void Head<TC>(ref TC c) where TC : struct, IContextCoder, allows ref struct
    {
        c.Uniform((uint)Array.IndexOf(Spec, Id) + 1, 32);
        if (Normalized) { Min = H.CodeSigned(ref c, TC.IsDecoding ? 0 : F!.Min); G = H.Code(ref c, TC.IsDecoding ? 0 : F!.G - 1, 1) + 1; }
        Start(ref c);
    }
    public static readonly int[] Spec = [1, 9, 3, 7, 12, 14, 23, 17, 15];
    public ulong[] Prepare(long[] v) { var x = new ulong[v.Length]; for (int i = 0; i < x.Length; i++) x[i] = Normalized ? F!.Norm(v[i]) : (ulong)v[i]; return x; }
    public override long[] Code<TC>(ref TC c, long[] v)
    {
        if (N == 0) return []; var x = TC.IsDecoding ? new ulong[N] : Prepare(v); Head(ref c);
        const int B = 1024; for (int i = 0; i < N; i += B) Block(ref c, x, i, Math.Min(N, i + B));
        if (!TC.IsDecoding) return v;
        var r = new long[N]; for (int i = 0; i < N; i++) { if (!Normalized) { r[i] = (long)x[i]; continue; } var y = (UInt128)x[i] * G; if (y > (UInt128)((Int128)long.MaxValue - Min)) throw new InvalidDataException("値が型の範囲を超えました。"); r[i] = unchecked(Min + (long)(ulong)y); } return r;
    }
    /// 0〜max の値を同じ出やすさで書く。上を細かく(2^15〜2^16 種類)、下をそのまま。
    protected static ulong Uni<TC>(ref TC c, ulong x, ulong max) where TC : struct, IContextCoder, allows ref struct
    {
        if (max == 0) return 0; int bits = 64 - BitOperations.LeadingZeroCount(max), s = Math.Max(0, bits - 30);
        uint t = (uint)(max >> s), h = c.Uniform((uint)(x >> s), t + 1); if (s == 0) return h;
        ulong mask = (1UL << s) - 1; if (h == t) return (ulong)h << s | Uni(ref c, x & mask, max & mask);
        ulong low = 0; for (int left = s; left > 0;) { int n = Math.Min(16, left); left -= n; low = low << n | c.Raw((uint)(x >> left) & ((1u << n) - 1), n); }
        return (ulong)h << s | low;
    }
}
public sealed class IntRaw : Way { readonly IntModel _i; public IntRaw() => _i = Integer(); public override int Id => 0; public override bool Normalized => false; public override void Start<TC>(ref TC c) { } public override ulong Row<TC>(ref TC c, ulong x) => (ulong)_i.CodeSigned(ref c, (long)x); }
public sealed class Const : Way { public override int Id => 1; public override void Start<TC>(ref TC c) { } public override ulong Row<TC>(ref TC c, ulong x) => 0; }
public sealed class Arith : Way
{
    public long Step; ulong _next; bool _first; public override int Id => 2;
    public override void Start<TC>(ref TC c) { _first = true; Step = H.CodeSigned(ref c, Step, 2); }
    public override ulong Row<TC>(ref TC c, ulong x) { if (_first) { _next = H.Code(ref c, x, 2); _first = false; } ulong y = _next; _next += (ulong)Step; return y; }
}
public sealed class IntCtx(bool ctx) : IntBase(ctx ? 65 : 1) { int _p; public override int Id => ctx ? 4 : 3; public override void Start<TC>(ref TC c) => _p = 0; public override ulong Row<TC>(ref TC c, ulong x) { x = I.Code(ref c, x, ctx ? _p : 0); _p = 64 - BitOperations.LeadingZeroCount(x); return x; } }
public abstract class IntBase : Way { protected readonly IntModel I; protected IntBase(int contexts) => I = Integer(contexts); }
/// 前との差。kind 0 = 大きさ + 符号の印、1 = 仕様の CodeSigned、2 = 前の差のけた数を文脈に
public sealed class Delta : IntBase
{
    readonly int _kind; readonly FlagModel _sign; ulong _prev; int _p, _s; public Delta(int kind) : base(kind == 2 ? 65 : 1) { _kind = kind; _sign = Flag(2); }
    public override int Id => 5 + _kind; public override void Start<TC>(ref TC c) { _prev = 0; _p = _s = 0; }
    public override ulong Row<TC>(ref TC c, ulong x)
    {
        long d = (long)(x - _prev);
        if (_kind == 1) d = I.CodeSigned(ref c, d);
        else { ulong a = I.Code(ref c, Mag(d), _kind == 2 ? _p : 0); _p = 64 - BitOperations.LeadingZeroCount(a); if (a != 0) { bool neg = _sign.Code(ref c, d < 0, _kind == 2 ? _s : 0); _s = neg ? 1 : 0; d = Signed(a, neg); } else d = 0; }
        return _prev += (ulong)d;
    }
}
public sealed class Delta2 : IntBase
{
    readonly FlagModel _sign; ulong _prev, _d; public Delta2() : base(1) => _sign = Flag(); public override int Id => 8; public override void Start<TC>(ref TC c) => _prev = _d = 0;
    public override ulong Row<TC>(ref TC c, ulong x) { long e = (long)(x - _prev - _d); ulong a = I.Code(ref c, Mag(e)); e = a == 0 ? 0 : _sign.Code(ref c, e < 0) ? -(long)a : (long)a; _d += (ulong)e; return _prev += _d; }
}
public sealed class Whole : Way { ulong _r; public override int Id => 9; public override void Start<TC>(ref TC c) => _r = H.Code(ref c, TC.IsDecoding ? 0 : F!.R, 2); public override ulong Row<TC>(ref TC c, ulong x) => Uni(ref c, x, _r); }
/// 値の一覧 + 番号。kind 0 公平、1 固定の表、2 表から減らす、3 Frequent、4 Runs、5 直前の番号を文脈にした Frequent
public sealed class Listed : Way
{
    readonly int _kind; readonly IntModel _list, _count; readonly FlagModel _same; readonly NumberModel? _num; ulong[] _keys = []; Fenwick? _f; int _prev; bool _one;
    public Listed(int kind, int k)
    {
        _kind = kind; _list = Integer(); _count = Integer(); _same = Flag(); int bits = Math.Max(1, 32 - BitOperations.LeadingZeroCount((uint)Math.Max(1, k - 1)));
        if (kind is 3 or 4) _num = Number(kind == 3 ? NumberStyle.Frequent : NumberStyle.Runs, 1, 16); if (kind == 5) _num = Number(NumberStyle.Frequent, k + 1, bits);
    }
    public override int Id => 10 + _kind;
    public override void Start<TC>(ref TC c)
    {
        int k = (int)Math.Min(int.MaxValue, H.Code(ref c, TC.IsDecoding ? 0 : (ulong)F!.Keys.Length, 2)); if (k < 1 || k > N) throw new InvalidDataException("種類の数が行数と合いません。"); _keys = TC.IsDecoding ? new ulong[k] : F!.Keys; _prev = k;
        for (int i = 1; i < k; i++) { ulong y = _keys[i - 1] + 1 + _list.Code(ref c, TC.IsDecoding ? 0 : _keys[i] - _keys[i - 1] - 1); if (TC.IsDecoding) _keys[i] = y; }
        if (_kind is 1 or 2)
        {
            var n = TC.IsDecoding ? new int[k] : (int[])F!.Counts.Clone(); _one = _same.Code(ref c, !TC.IsDecoding && k == N);
            for (int i = 0; i < k; i++) n[i] = _one ? 1 : 1 + (int)Math.Min(int.MaxValue - 1, _count.Code(ref c, (ulong)(n[i] - 1))); long all = 0; foreach (int z in n) all += z; if (all != N) throw new InvalidDataException("回数の合計が行数と違います。"); _f = new(n);
        }
    }
    public double Prime(double scale) => _num!.Prime(F!.Counts, scale);
    public override ulong Row<TC>(ref TC c, ulong x)
    {
        int i = TC.IsDecoding ? 0 : Array.BinarySearch(_keys, x);
        switch (_kind) { case 0: i = (int)Uni(ref c, (ulong)i, (ulong)_keys.Length - 1); break; case 1: i = c.Counted(i, _f!); break; case 2: i = c.Counted(i, _f!); _f!.Add(i, -1); break; default: i = _num!.Code(ref c, i, _keys.Length, _kind == 5 ? _prev : 0); _prev = i; break; }
        return _keys[i];
    }
}
/// よく出る値だけを一覧にし、ほかは「外」の印と値で書く
public sealed class ListedEsc : IntBase
{
    readonly IntModel _list; readonly NumberModel _num; ulong[] _keys = []; bool _u; ulong _r; public ListedEsc() : base(1) { _list = Integer(); _num = Number(NumberStyle.Frequent, 1, 16); }
    public override int Id => 16;
    public override void Start<TC>(ref TC c)
    {
        int k = (int)H.Code(ref c, TC.IsDecoding ? 0 : (ulong)E!.Frequent.Length, 2); _keys = TC.IsDecoding ? new ulong[k] : E!.Frequent; ulong p = 0;
        for (int i = 0; i < k; i++) { ulong y = p + _list.Code(ref c, TC.IsDecoding ? 0 : _keys[i] - p); if (TC.IsDecoding) _keys[i] = y; p = y + 1; }
        _u = c.Uniform(!TC.IsDecoding && E!.EscUniform ? 1u : 0, 2) == 1; if (_u) _r = H.Code(ref c, TC.IsDecoding ? 0 : F!.R, 2);
    }
    public override ulong Row<TC>(ref TC c, ulong x) { int i = TC.IsDecoding ? 0 : Math.Max(0, Array.BinarySearch(_keys, x) + 1); i = _num.Code(ref c, i, _keys.Length + 1); return i > 0 ? _keys[i - 1] : _u ? Uni(ref c, x, _r) : I.Code(ref c, x); }
}
/// よく出る差だけを一覧にする
public sealed class DeltaEsc : IntBase
{
    readonly IntModel _list; readonly NumberModel _num; readonly FlagModel _sign; long[] _keys = []; ulong _prev; public DeltaEsc() : base(1) { _list = Integer(2); _num = Number(NumberStyle.Frequent, 1, 16); _sign = Flag(); }
    public override int Id => 17;
    public override void Start<TC>(ref TC c)
    {
        _prev = 0; ulong kk = H.Code(ref c, TC.IsDecoding ? 0 : (ulong)E!.Deltas.Length, 2); if (kk > 65535) throw new InvalidDataException("差の一覧が大きすぎます。"); int k = (int)kk; _keys = TC.IsDecoding ? new long[k] : E!.Deltas;
        for (int i = 0; i < k; i++) { long y = i == 0 ? _list.CodeSigned(ref c, _keys[0]) : _keys[i - 1] + 1 + (long)_list.Code(ref c, (ulong)(_keys[i] - _keys[i - 1] - 1), 1); if (TC.IsDecoding) _keys[i] = y; }
    }
    public override ulong Row<TC>(ref TC c, ulong x)
    {
        long d = (long)(x - _prev); int i = TC.IsDecoding ? 0 : Math.Max(0, Array.BinarySearch(_keys, d) + 1); i = _num.Code(ref c, i, _keys.Length + 1);
        if (i > 0) d = _keys[i - 1]; else { ulong a = I.Code(ref c, Mag(d)); d = a == 0 ? 0 : Signed(a, _sign.Code(ref c, d < 0)); if (Array.BinarySearch(_keys, d) >= 0) throw new InvalidDataException("一覧にある差が、外として出ました。"); }
        return _prev += (ulong)d;
    }
}
/// 外れ値を分ける。中心の範囲は公平に書く
public sealed class Outlier : IntBase
{
    readonly FlagModel _in; ulong _lo, _hi; bool _p; public Outlier() : base(1) => _in = Flag(2); public override int Id => 18;
    public override void Start<TC>(ref TC c) { _p = false; _lo = H.Code(ref c, TC.IsDecoding ? 0 : E!.Lo, 2); _hi = _lo + H.Code(ref c, TC.IsDecoding ? 0 : E!.Hi - E.Lo, 2); }
    public override ulong Row<TC>(ref TC c, ulong x) { _p = _in.Code(ref c, x < _lo || x > _hi, _p ? 1 : 0); return _p ? I.Code(ref c, x) : _lo + Uni(ref c, x - _lo, _hi - _lo); }
}
/// 塊ごとの範囲。size は 1024 の約数
public sealed class BlockRange : IntBase
{
    readonly int _size; readonly FlagModel _sign; ulong _lo; public BlockRange(int size) : base(2) { _size = size; _sign = Flag(); }
    public override int Id => _size == 1024 ? 19 : 20; public override void Start<TC>(ref TC c) => _lo = 0; public override ulong Row<TC>(ref TC c, ulong x) => throw new NotSupportedException();
    public override void Block<TC>(ref TC c, ulong[] x, int from, int to)
    {
        for (int s = from; s < to; s += _size)
        {
            int e = Math.Min(to, s + _size); ulong lo = ulong.MaxValue, hi = 0; if (!TC.IsDecoding) for (int i = s; i < e; i++) { lo = Math.Min(lo, x[i]); hi = Math.Max(hi, x[i]); }
            long d = (long)(lo - _lo); ulong a = I.Code(ref c, Mag(d)); d = a == 0 ? 0 : _sign.Code(ref c, d < 0) ? -(long)a : (long)a; lo = _lo += (ulong)d; ulong w = I.Code(ref c, hi - lo, 1);
            for (int i = s; i < e; i++) x[i] = lo + Uni(ref c, x[i] - lo, w);
        }
    }
}
/// 1,024 行の塊ごとに、範囲 / 差 / 整数 / 一覧+Frequent から選ぶ。選ばれなかった書き方の表も学習だけは進める
public sealed class Mixed : Way
{
    readonly Way[] _w; readonly SymbolModel _mode; readonly bool _list; int[] _modes = []; int _at, _pm;
    public Mixed(int k, bool list) { _list = list; Way[] w = [new BlockRange(1024), new Delta(0), new IntCtx(false)]; if (list) w = [.. w, new Listed(4, k)]; _w = w; foreach (var m in _w) Child(m); _mode = Symbols(4, 5); }
    public override int Id => 21;
    public override void Start<TC>(ref TC c)
    {
        _at = 0; _pm = 4; c.Uniform(_list ? 1u : 0, 2);
        foreach (var m in _w) { m.F = F; m.N = N; m.Start(ref c); }
    }
    public int[] Plan(ulong[] x)
    {
        var modes = new List<int>(); var s = new Mixed(F!.Keys.Length, _list); s.Reset(); var cc = new CostCoder(); foreach (var m in s._w) { m.F = F; m.N = N; m.Start(ref cc); }
        for (int i = 0; i < x.Length; i += 1024) { double best = 1e300; int bm = 0; for (int j = 0; j < s._w.Length; j++) { cc.Bits = 0; s._w[j].Block(ref cc, x, i, Math.Min(x.Length, i + 1024)); if (cc.Bits < best) { best = cc.Bits; bm = j; } } modes.Add(bm); }
        return _modes = [.. modes];
    }
    public override ulong Row<TC>(ref TC c, ulong x) => throw new NotSupportedException();
    public override void Block<TC>(ref TC c, ulong[] x, int from, int to)
    {
        int m = _mode.Code(ref c, TC.IsDecoding ? 0 : _modes[_at], _pm); _at++; _pm = m; _w[m].Block(ref c, x, from, to);
        var q = new CostCoder(); for (int j = 0; j < _w.Length; j++) if (j != m) _w[j].Block(ref q, x, from, to);
    }
}

/// 値の一覧 + 「この値の次に、前は何が来たか」の予想。2 つ前までの組で引き、なければ 1 つ前で引く。外れたら Frequent
public sealed class Follow : Way
{
    readonly IntModel _list; readonly FlagModel _hit; readonly NumberModel _num; ulong[] _keys = []; int[] _one = [], _two = []; int _a, _b, _run; public Follow() { _list = Integer(); _hit = Flag(48); _num = Number(NumberStyle.Frequent, 1, 16); }
    public override int Id => 23;
    public override void Start<TC>(ref TC c)
    {
        int k = (int)Math.Min(int.MaxValue, H.Code(ref c, TC.IsDecoding ? 0 : (ulong)F!.Keys.Length, 2)); if (k < 1 || k > N) throw new InvalidDataException("種類の数が行数と合いません。"); _keys = TC.IsDecoding ? new ulong[k] : F!.Keys;
        for (int i = 1; i < k; i++) { ulong y = _keys[i - 1] + 1 + _list.Code(ref c, TC.IsDecoding ? 0 : _keys[i] - _keys[i - 1] - 1); if (TC.IsDecoding) _keys[i] = y; }
        _one = new int[k + 1]; _two = new int[65536]; _a = _b = k; _run = 0;
    }
    public double Prime(double scale) => _num.Prime(F!.Counts, scale);
    public override ulong Row<TC>(ref TC c, ulong x)
    {
        int i = TC.IsDecoding ? 0 : Array.BinarySearch(_keys, x); if (_keys.Length == 1) return _keys[0]; uint h = ((uint)_a * 2654435761u + (uint)_b * 40503u * 65537u) >> 16;
        int p = _two[h], level = 2; if (p == 0) { p = _one[_a]; level = 1; } if (p == 0) { p = _a + 2; level = 0; if (p > _keys.Length) p = 1; } p--;
        if (_hit.Code(ref c, i == p, level * 16 + Math.Min(_run, 15))) { i = p; _run++; } else { _run = 0; i = _num.Code(ref c, i, _keys.Length); if (i == p) throw new InvalidDataException("予想と同じ番号が、外れとして出ました。"); }
        _two[h] = i + 1; _one[_a] = i + 1; _b = _a; _a = i; return _keys[i];
    }
}
