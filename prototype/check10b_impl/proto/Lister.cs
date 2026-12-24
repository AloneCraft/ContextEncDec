using System.Runtime.CompilerServices; using ContextEncDec;
sealed class Lister(bool rep, bool two)
{
    readonly IntM _n = new(), _a = new(), _b = new(); readonly Cdf16[] _hi = New(256), _lo = New(4096), _hi2 = New(two ? 65536 : 1), _lo2 = New(two ? 1 << 18 : 1); readonly BitModel[] _hit = Hits(); byte[] _past = new byte[1 << 16]; readonly int[] _at = new int[65536]; int _count = 1; CostCoder _z;
    static Cdf16[] New(int n) { var a = new Cdf16[n]; Array.Fill(a, Cdf16.Uniform()); return a; } static BitModel[] Hits() { var a = new BitModel[32]; Array.Fill(a, BitModel.Uniform); return a; }
    static int Seen(ref Cdf16 c) => Unsafe.Add(ref Unsafe.As<Cdf16, ushort>(ref c), 15);
    int Sym<TC>(ref TC c, int s, ref Cdf16 one, ref Cdf16 big) where TC : struct, IContextCoder, allows ref struct
    { if (Seen(ref big) >= 3) { s = c.Symbol(s, ref big); _z.Symbol(s, ref one); } else { s = c.Symbol(s, ref one); _z.Symbol(s, ref big); } return s; }
    int Byte<TC>(ref TC c, int v, int p, int pp) where TC : struct, IContextCoder, allows ref struct
    {
        if (!two) { int h = c.Symbol(v >> 4, ref _hi[p]); return h << 4 | c.Symbol(v & 15, ref _lo[p * 16 + h]); }
        int x = pp << 8 | p, g = Sym(ref c, v >> 4, ref _hi[p], ref _hi2[x]); return g << 4 | Sym(ref c, v & 15, ref _lo[p * 16 + g], ref _lo2[(uint)(x * 16 + g) * 2654435761u >> 14]);
    }
    public void Code<TC>(ref TC c, byte[][] w) where TC : struct, IContextCoder, allows ref struct
    {
        if ((int)_n.Code(ref c, (ulong)w.Length) != w.Length) throw new InvalidDataException(); byte[] last = [];
        for (int i = 0; i < w.Length; i++)
        {
            int same = TC.IsDecoding ? 0 : w[i].AsSpan().CommonPrefixLength(last); same = (int)_a.Code(ref c, (ulong)same); int rest = (int)_b.Code(ref c, TC.IsDecoding ? 0 : (ulong)(w[i].Length - same));
            var r = TC.IsDecoding ? new byte[same + rest] : w[i]; if (TC.IsDecoding) last.AsSpan(0, same).CopyTo(r); int p = same > 0 ? r[same - 1] : 0, pp = same > 1 ? r[same - 2] : 0, ptr = 0, run = 0; uint h = 0; for (int j = Math.Max(0, same - 4); j < same; j++) h = h << 8 | r[j];
            for (int j = same; j < r.Length; j++)
            {
                int b = r[j];
                if (rep)
                {
                    if (_count == _past.Length) Array.Resize(ref _past, _past.Length * 2); uint slot = h * 2654435761u >> 16; if (ptr == 0) { ptr = _at[slot]; run = 0; } _at[slot] = _count;
                    if (ptr != 0) { byte guess = _past[ptr]; if (c.Bit(b == guess ? 1 : 0, ref _hit[Math.Min(run, 31)]) != 0) { b = guess; ptr++; run++; } else { ptr = run = 0; b = Byte(ref c, b, p, pp); } } else b = Byte(ref c, b, p, pp);
                    _past[_count++] = (byte)b; h = h << 8 | (uint)b;
                }
                else b = Byte(ref c, b, p, pp);
                r[j] = (byte)b; pp = p; p = b;
            }
            last = w[i] = r;
        }
    }
}
