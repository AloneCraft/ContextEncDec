using System.Numerics;
using System.Text;

namespace ContextEncDec.Tests;

/// <summary>
/// 仕様書 5、6 章の文章から、速さを考えずに別に書いた符号化器。本体と同じバイト列になるかを確かめる手本。
/// 桁上がりは、書いた語へ戻って足す。本体の「待っている語を数える」方法とは別の計算になる。
/// </summary>
internal sealed class SimpleCoder
{
    public ulong Low, Range = ulong.MaxValue;
    private readonly List<uint> _words = [];

    /// <summary>和がちょうど 2^64 になった回数。</summary>
    public int ExactCarries;
    /// <summary>1 回の桁上がりで、続けて 0 に戻った語の数の最大。</summary>
    public int LongestCarry;

    public void Narrow(ulong offset, ulong width)
    {
        Assert.True(width > 0);
        UInt128 low = (UInt128)Low + offset;
        if (low == (UInt128)1 << 64) ExactCarries++;
        if (low >> 64 != 0) Carry();
        Low = (ulong)low;
        Range = width;
        if (width >= 1UL << 32) return;
        _words.Add((uint)(Low >> 32));
        Low <<= 32;
        Range <<= 32;
        Assert.True(Range >= 1UL << 32);            // 送り出しは 1 回以内で済む
    }

    private void Carry()
    {
        int at = _words.Count - 1, zeros = 0;
        while (++_words[at] == 0) { at--; zeros++; }
        LongestCarry = Math.Max(LongestCarry, zeros);
    }

    public byte[] Finish()
    {
        int u = (int)Math.Floor(BigInteger.Log(Range, 2)) - 1;
        while (BigInteger.One << u + 2 <= Range) u++;
        while (BigInteger.One << u + 1 > Range) u--;
        int k = (64 - u + 7) / 8;
        UInt128 step = (UInt128)1 << 64 - 8 * k, v = (Low + step - 1) / step * step;
        if (v >> 64 != 0) Carry();
        var bytes = new List<byte>();
        foreach (uint w in _words) bytes.AddRange([(byte)(w >> 24), (byte)(w >> 16), (byte)(w >> 8), (byte)w]);
        for (int i = 0; i < k; i++) bytes.Add((byte)((ulong)v >> 56 - 8 * i));
        return [.. bytes];
    }

    public void Raw(uint v, int n)
    {
        if (n == 0) return;
        if (n > 16) { Raw(v >> 16, n - 16); Raw(v & 0xFFFF, 16); return; }
        ulong r = Range >> n;
        Narrow(r * v, r);
    }

    public void Uniform(uint v, uint n)
    {
        if (n == 1) return;
        ulong r = Range / n;
        Narrow(r * v, r);
    }

    // ---- 表 ----
    private static int Rate(int n) => Math.Min(6, (int)Math.Floor(Math.Log2(n + 1)) + 1);

    private sealed class Table(int kinds)
    {
        private readonly int[] _c = [.. Enumerable.Range(0, 15).Select(i => i + 1 >= kinds ? 32768 : (i + 1) * 32768 / kinds)];
        private int _n;
        public int F(int i) => _c[i] - (_c[i] >> 9) + 4 * (i + 1);
        public void Learn(int s)
        {
            for (int i = 0; i < 15; i++) if (i >= s) _c[i] += 32768 - _c[i] >> Rate(_n); else _c[i] -= _c[i] >> Rate(_n);
            if (_n < 31) _n++;
        }
    }

    private sealed class Coin { public int P0 = 32768, N; }

    private void Symbol(int s, Table t)
    {
        ulong r = Range >> 15, lo = s == 0 ? 0 : r * (ulong)t.F(s - 1), hi = s == 15 ? Range : r * (ulong)t.F(s);
        Narrow(lo, hi - lo);
        t.Learn(s);
    }

    private void Bit(bool one, Coin m)
    {
        ulong bound = (Range >> 16) * (ulong)m.P0;
        if (one) Narrow(bound, Range - bound); else Narrow(0, bound);
        m.P0 = one ? m.P0 - (m.P0 >> Rate(m.N)) : m.P0 + (65535 - m.P0 >> Rate(m.N));
        if (m.N < 31) m.N++;
    }

    // 表は、使う所の名前で引く。宣言の順番や番号の計算には頼らない。
    private readonly Dictionary<object, Table> _tables = [];
    private readonly Dictionary<object, Coin> _coins = [];
    private void Symbol(int s, int kinds, object key) => Symbol(s, _tables.TryGetValue(key, out var t) ? t : _tables[key] = new Table(kinds));
    private void Bit(bool one, object key) => Bit(one, _coins.TryGetValue(key, out var m) ? m : _coins[key] = new Coin());

    // ---- 値 ----
    private void Integer(object name, ulong v, int context)
    {
        int bits = v.ToString("b").TrimStart('0').Length, len = 0;
        for (int turn = 0; turn < 5; turn++)
        {
            int s = Math.Min(bits - len, 15);
            Symbol(s, 16, (name, "けた数", context, turn));
            len += s;
            if (s < 15) break;
        }
        if (len < 2) return;
        string rest = v.ToString("b")[1..];                    // 先頭の 1 を除いた残り
        int h = Math.Min(4, rest.Length);
        Symbol(Convert.ToInt32(rest[..h], 2), 1 << h, (name, "上位", len));
        for (rest = rest[h..]; rest.Length > 0; rest = rest[Math.Min(16, rest.Length)..])
        {
            string part = rest[..Math.Min(16, rest.Length)];
            Raw(Convert.ToUInt32(part, 2), part.Length);
        }
    }

    private sealed class Words
    {
        public readonly List<string> Known = [];
        public readonly Dictionary<string, int> At = [];
        public long Chars;
        public List<byte> Past = [];
        public Dictionary<uint, int> Where = [];
    }
    private readonly Dictionary<int, Words> _words2 = [];

    private void Text(int name, string? v, int context, bool repeats)
    {
        if (!_words2.TryGetValue(name, out var w)) w = _words2[name] = new Words();
        var kind = (name, "種別", context);
        if (v is null) { Symbol(3, 4, kind); return; }
        if (w.At.TryGetValue(v, out int at))
        {
            Symbol(0, 4, kind);
            Integer((name, "番号"), (ulong)(w.Known.Count - 1 - at), context);
            return;
        }
        byte[] bytes;
        try { bytes = new UTF8Encoding(false, true).GetBytes(v); Symbol(1, 4, kind); }
        catch (EncoderFallbackException) { bytes = [.. v.SelectMany(ch => new[] { (byte)(ch & 255), (byte)(ch >> 8) })]; Symbol(2, 4, kind); }
        Integer((name, "バイト数"), (ulong)bytes.Length, 0);

        if (repeats && w.Past.Count >= 1048576) { w.Past = []; w.Where = []; }
        uint h = 0;
        int before = 0, run = 0;
        int? guess = null;
        foreach (byte b in bytes)
        {
            bool hit = false;
            if (repeats)
            {
                uint place = (uint)((ulong)h * 2654435761 % (1UL << 32)) >> 16;
                if (guess is null) { guess = w.Where.TryGetValue(place, out int seen) ? seen : null; run = 0; }
                w.Where[place] = w.Past.Count;
                if (guess is { } g)
                {
                    hit = w.Past[g] == b;
                    Bit(hit, (name, "当たり", Math.Min(run, 31)));
                    if (hit) { guess = g + 1; run++; } else { guess = null; run = 0; }
                }
                w.Past.Add(b);
                h = h << 8 | b;
            }
            if (!hit) { Symbol(b >> 4, 16, (name, "上", before)); Symbol(b & 15, 16, (name, "下", before, b >> 4)); }
            before = b;
        }
        if (w.Known.Count >= 65536 || w.Chars > 4194304) { w.Known.Clear(); w.At.Clear(); w.Chars = 0; }
        w.At[v] = w.Known.Count;
        w.Known.Add(v);
        w.Chars += v.Length;
    }

    private readonly Dictionary<int, (int Previous, int Move)> _numbers = [];

    private void Number(int name, ModelSpec s, int v, int n, int context)
    {
        var (previous, move) = _numbers.GetValueOrDefault(name, (-1, 2));
        if (n == 1) { _numbers[name] = (0, move); return; }
        if (s.Style == NumberStyle.Even) Uniform((uint)v, (uint)n);
        if (s.Style == NumberStyle.Frequent) Frequent(name, s, v, n, context);
        if (s.Style == NumberStyle.Runs)
        {
            int now = v == previous ? 0 : v == previous + 1 ? 1 : 2;
            Symbol(now, 3, (name, "動き", context, move));
            if (now == 2) Frequent(name, s, v, n, context);
            move = now;
        }
        if (s.Style == NumberStyle.Ascending)
        {
            int step = v - Math.Max(previous, 0);
            Integer((name, "差"), (ulong)step, context * 3 + move);
            move = Math.Min(step, 2);
        }
        _numbers[name] = (v, move);
    }

    private void Frequent(int name, ModelSpec s, int v, int n, int context)
    {
        int bits = (n - 1).ToString("b").Length, low = Math.Max(0, bits - s.LearnedBits);
        long p = 0;
        for (int at = bits - 1; at >= low; at--)
        {
            bool one = (v >> at) % 2 == 1;
            if (2 * p + 1 << at >= n) Assert.False(one); else Bit(one, (name, "けた", context, (1L << bits - 1 - at) + p));
            p = 2 * p + (one ? 1 : 0);
        }
        if (low > 0) Uniform((uint)(v - (p << low)), (uint)Math.Min(1L << low, n - (p << low)));
    }

    public static byte[] Encode(ModelSpec[] specs, Op[] ops)
    {
        var c = new SimpleCoder();
        foreach (var op in ops)
        {
            switch (op.Kind)
            {
                case 'r': c.Raw((uint)op.Value, op.Extra); break;
                case 'u': c.Uniform((uint)op.Value, (uint)op.Extra); break;
                case 'y' when specs[op.Model].Symbols <= 16: c.Symbol((int)op.Value, specs[op.Model].Symbols, (op.Model, op.Context)); break;
                case 'y':
                    c.Symbol((int)op.Value / 16, (specs[op.Model].Symbols + 15) / 16, (op.Model, op.Context));
                    c.Symbol((int)op.Value % 16, 16, (op.Model, op.Context, (int)op.Value / 16));
                    break;
                case 'f': c.Bit(op.Value != 0, (op.Model, op.Context)); break;
                case 'i': c.Integer(op.Model, op.Value, op.Context); break;
                case 's': c.Integer(op.Model, (long)op.Value >= 0 ? op.Value * 2 : ~op.Value * 2 + 1, op.Context); break;
                case 't': c.Text(op.Model, op.Text, op.Context, specs[op.Model].Repeats); break;
                default: c.Number(op.Model, specs[op.Model], (int)op.Value, op.Extra, op.Context); break;
            }
        }
        return c.Finish();
    }
}
