using System.Numerics;
using System.Text;

namespace ContextEncDec.Tests;

/// <summary>
/// 仕様書 5、6 章の文章から、速さを考えずに別に書いた符号化器。本体と同じバイト列になるかを確かめる手本。
/// 桁上がりは、書いた語へ戻って足す。本体の「待っている語を数える」方法とは別の計算になる。
/// </summary>
internal sealed class SimpleCoder
{
    private readonly SimpleState _start;

    /// <summary>表ごとの、記号の出た回数。数えないなら null。</summary>
    public Dictionary<object, long[]>? Used;

    public SimpleCoder() : this(new SimpleState()) { }

    /// <param name="start">始まりの状態。書いていない表は、宣言したときのままにする。</param>
    public SimpleCoder(SimpleState start)
    {
        _start = start;
        foreach (var (name, words) in start.Words)
        {
            var w = WordsOf(name);
            foreach (string word in words) { w.At[word] = w.Known.Count; w.Known.Add(word); }
            w.Fixed = words.Length;
        }
    }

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

    public static int[] Even(int kinds) => [.. Enumerable.Range(0, 15).Select(i => i + 1 >= kinds ? 32768 : (i + 1) * 32768 / kinds)];

    private sealed class Table(int[] start, int n)
    {
        private readonly int[] _c = [.. start];
        private int _n = n;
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
    private void Symbol(int s, int kinds, object key)
    {
        var (c, n) = _start.Tables.GetValueOrDefault(key, (Even(kinds), 0));
        Count(key, s);
        Symbol(s, _tables.TryGetValue(key, out var t) ? t : _tables[key] = new Table(c, n));
    }
    private void Bit(bool one, object key)
    {
        var (p0, n) = _start.Coins.GetValueOrDefault(key, (32768, 0));
        Count(key, one ? 1 : 0);
        Bit(one, _coins.TryGetValue(key, out var m) ? m : _coins[key] = new Coin { P0 = p0, N = n });
    }
    private void Count(object key, int s)
    {
        if (Used is null) return;
        if (!Used.TryGetValue(key, out long[]? n)) n = Used[key] = new long[16];
        n[s]++;
    }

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
        public int Fixed;
        public List<byte> Past = [];
        public Dictionary<uint, int> Where = [];
    }
    private readonly Dictionary<int, Words> _words2 = [];

    private Words WordsOf(int name) => _words2.TryGetValue(name, out var w) ? w : _words2[name] = new Words();

    private void Text(int name, string? v, int context, bool repeats)
    {
        var w = WordsOf(name);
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

        Bytes(name, w, [], bytes, repeats);
        if (w.Known.Count - w.Fixed >= 65536 || w.Chars > 4194304)
        {
            string[] keep = [.. w.Known.Take(w.Fixed)];
            w.Known.Clear(); w.At.Clear(); w.Chars = 0;
            foreach (string word in keep) { w.At[word] = w.Known.Count; w.Known.Add(word); }
        }
        w.At[v] = w.Known.Count;
        w.Known.Add(v);
        w.Chars += v.Length;
    }

    private void Bytes(int name, Words w, byte[] head, byte[] bytes, bool repeats)
    {
        if (repeats && w.Past.Count >= 1048576) { w.Past = []; w.Where = []; }
        uint h = 0;
        foreach (byte b in head.TakeLast(4)) h = h << 8 | b;
        int before = head.LastOrDefault(), run = 0;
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
    }

    private readonly Dictionary<int, byte[]> _sorted = [];

    private void SortedText(int name, string v, bool repeats)
    {
        byte[] now = Encoding.UTF8.GetBytes(v), previous = _sorted.GetValueOrDefault(name, []);
        int same = now.Zip(previous).TakeWhile(p => p.First == p.Second).Count();
        Integer((name, "共通"), (ulong)same, 0);
        Integer((name, "残り"), (ulong)(now.Length - same), 0);
        Bytes(name, WordsOf(name), now[..same], now[same..], repeats);
        _sorted[name] = now;
    }

    // ---- 残り回数、広い範囲、番号表 ----
    private readonly Dictionary<int, int[]> _left = [];

    private void Begin(int name, int[] counts)
    {
        bool ones = counts.All(n => n == 1);
        Bit(ones, (name, "全部1"));
        if (!ones) foreach (int n in counts) Integer((name, "回数"), (ulong)n - 1, 0);
        _left[name] = [.. counts];
    }

    private void Counted(int name, int v)
    {
        int[] left = _left[name];
        ulong r = Range / (ulong)left.Sum();
        Narrow(r * (ulong)left[..v].Sum(), r * (ulong)left[v]);
        left[v]--;
    }

    private void Within(ulong v, ulong max)
    {
        if (max == 0) return;
        int s = Math.Max(0, max.ToString("b").Length - 30);
        ulong part = 1UL << s, t = max / part;
        Uniform((uint)(v / part), (uint)t + 1);
        if (s == 0) return;
        if (v / part == t) { Within(v % part, max % part); return; }
        string rest = (v % part).ToString("b").PadLeft(s, '0');
        for (; rest.Length > 0; rest = rest[Math.Min(16, rest.Length)..])
        {
            string piece = rest[..Math.Min(16, rest.Length)];
            Raw(Convert.ToUInt32(piece, 2), piece.Length);
        }
    }

    private readonly Dictionary<int, List<string>> _keys = [];
    private readonly HashSet<int> _begun = [];

    private void Refer(ModelSpec s, Op op)
    {
        var keys = _keys.GetValueOrDefault(s.Symbols, []);
        if (_begun.Add(op.Model)) Integer((op.Model, "件数"), (ulong)keys.Count, 0);
        if (op.Extra == 1) { Bit(op.Text is not null, (op.Model, "有無", op.Context)); if (op.Text is null) return; }
        int at = keys.IndexOf(op.Text!);
        if (op.Extra == 2) Number(op.Model, s, at - (int)(op.Max >> 32), (int)op.Max, op.Context); else Number(op.Model, s, at, keys.Count, op.Context);
    }

    private sealed class Chain { public int A, B, Hits; public Dictionary<uint, int> Two = []; public Dictionary<int, int> One = []; }
    private readonly Dictionary<int, Chain> _chains = [];

    private void Follow(int name, ModelSpec s, int v, int n)
    {
        if (n == 1) return;
        if (!_chains.TryGetValue(name, out var k)) k = _chains[name] = new Chain { A = n, B = n };
        uint h = (uint)(((ulong)k.A * 2654435761 + (ulong)k.B * 2654445111) % (1UL << 32) / 65536);
        int step = k.Two.TryGetValue(h, out int guess) ? 2 : k.One.TryGetValue(k.A, out guess) ? 1 : 0;
        if (step == 0) guess = k.A + 1 >= n ? 0 : k.A + 1;
        Bit(guess == v, (name, "当たり", step * 16 + Math.Min(k.Hits, 15)));
        k.Hits = guess == v ? k.Hits + 1 : 0;
        if (guess != v) Frequent(name, s, v, n, 0);
        k.Two[h] = k.One[k.A] = v;
        (k.A, k.B) = (v, k.A);
    }

    private readonly Dictionary<int, (int Previous, int Move)> _numbers = [];

    private void Number(int name, ModelSpec s, int v, int n, int context)
    {
        if (s.Style == NumberStyle.Follow) { Follow(name, s, v, n); return; }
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

    public static byte[] Encode(ModelSpec[] specs, Op[] ops, SimpleState? start = null)
    {
        var c = new SimpleCoder(start ?? new SimpleState());
        c.Write(specs, ops);
        return c.Finish();
    }

    /// <summary>学習を続けたまま、次の塊を始める。</summary>
    public void NextBlock()
    {
        _words.Clear();
        (Low, Range) = (0, ulong.MaxValue);
    }

    public void Write(ModelSpec[] specs, Op[] ops)
    {
        var c = this;
        foreach (var op in ops)
        {
            switch (op.Kind)
            {
                case 'w': c.Within(op.Value, op.Max); break;
                case 'b': c.Begin(op.Model, [.. op.Text!.Split(',').Select(int.Parse)]); break;
                case 'c': c.Counted(op.Model, (int)op.Value); break;
                case 'o': c.SortedText(op.Model, op.Text!, specs[op.Model].Repeats); break;
                case 'k': if (!c._keys.TryAdd(op.Model, [op.Text!])) c._keys[op.Model].Add(op.Text!); break;
                case 'p': c.Refer(specs[op.Model], op); break;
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
    }
}
