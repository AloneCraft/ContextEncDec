using System.Numerics; namespace ContextEncDec;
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
