using System.Text.Json; using ContextEncDec;
var jo = new JsonDocumentOptions { MaxDepth = 64 }; using var o = new StreamWriter(args[1]);
foreach (var line in File.ReadLines(args[0]))
{
    var j = JsonDocument.Parse(line, jo).RootElement; string r;
    try
    {
        switch (j.GetProperty("k").GetString())
        {
            case "way":
                {
                    long[] v = j.TryGetProperty("u", out var uu) ? [.. uu.EnumerateArray().Select(x => unchecked((long)(x.GetUInt64() ^ 1UL << 63)))] : [.. j.GetProperty("v").EnumerateArray().Select(x => x.GetInt64())]; int w = Way.Spec[j.GetProperty("way").GetInt32() - 1];
                    if (v.Length == 0) { r = "ok " + Convert.ToHexString(ContextCoder.Encode(v, new Const())); break; }
                    var f = Facts.Scan(v, false); if (!Make.Can(w, f, false)) { r = "NO"; break; }
                    var e = new Extra(); if (j.TryGetProperty("d", out var dd)) e.Deltas = [.. dd.EnumerateArray().Select(x => x.GetInt64())]; if (j.TryGetProperty("auto", out _)) { var nx = v.Select(f.Norm).ToArray(); e = Est.Extras(f, nx, Est.Chunks(nx.Length)); }
                    var m = Make.New(w, f.Keys.Length); m.N = v.Length; m.F = f; m.E = e; var b = ContextCoder.Encode(v, m);
                    bool same = Dec(b, v.Length, out int back).AsSpan().SequenceEqual(v) && back == w; r = (same ? "ok " : "NG ") + Convert.ToHexString(b); if (j.TryGetProperty("auto", out _)) r += " " + string.Join(",", e.Deltas); break;
                }
            case "dec": { var y = Dec(Convert.FromHexString(j.GetProperty("b").GetString()!), j.GetProperty("n").GetInt32(), out int w); r = "ok " + (Array.IndexOf(Way.Spec, w) + 1) + " " + string.Join(",", y); break; }
            case "list":
                {
                    byte[][] w = [.. j.GetProperty("v").EnumerateArray().Select(x => Convert.FromHexString(x.GetString()!))]; bool rep = j.GetProperty("rep").GetBoolean();
                    var b = new Buf(); var e = new RangeEncoder<BufSink>(new BufSink(b)); new Lister(rep, false).Code(ref e, w); e.Finish(); r = "ok " + Convert.ToHexString(b.B, 0, b.N); break;
                }
            default: { var m = new Ops(j); r = "ok " + Convert.ToHexString(ContextCoder.Encode(0, m)); break; }
        }
    }
    catch (Exception ex) { r = "EX " + ex.GetType().Name + " " + ex.Message.Split('\n')[0]; }
    o.WriteLine(r);
}
static long[] Dec(byte[] b, int n, out int id)
{
    var c = new RangeDecoder(b); uint q = c.Uniform(0, 32); if (q is < 1 or > 9) throw new InvalidDataException("way"); id = Way.Spec[q - 1]; var m = Make.New(id, id == 15 ? 256 : 65536); m.N = n; return ContextCoder.Decode(b, m);
}
sealed class UniX : Way { public override int Id => 0; public override void Start<TC>(ref TC c) { } public override ulong Row<TC>(ref TC c, ulong x) => 0; public static ulong Go<TC>(ref TC c, ulong x, ulong max) where TC : struct, IContextCoder, allows ref struct => Uni(ref c, x, max); }
sealed class Ops : ContextModel<int>
{
    readonly JsonElement _j; readonly NumberModel[] _n;
    public Ops(JsonElement j) { _j = j; _n = [.. j.GetProperty("num").EnumerateArray().Select(x => Number(Enum.Parse<NumberStyle>(x[0].GetString()!), x[1].GetInt32(), x[2].GetInt32()))]; }
    public override int Code<TC>(ref TC c, int _)
    {
        var bits = new BitModel[4]; Array.Fill(bits, BitModel.Uniform); int[] ks = [.. _j.GetProperty("K").EnumerateArray().Select(x => x.GetInt32())]; var sy = new Cdf16[ks.Length]; for (int i = 0; i < ks.Length; i++) sy[i] = Cdf16.Uniform(ks[i]);
        Fenwick f = new([.. _j.GetProperty("cnt").EnumerateArray().Select(x => x.GetInt32())]);
        foreach (var p in _j.GetProperty("ops").EnumerateArray())
            switch (p[0].GetString())
            {
                case "B": c.Bit(p[2].GetInt32(), ref bits[p[1].GetInt32()]); break;
                case "S": c.Symbol(p[2].GetInt32(), ref sy[p[1].GetInt32()]); break;
                case "R": c.Raw(p[1].GetUInt32(), p[2].GetInt32()); break;
                case "U": c.Uniform(p[1].GetUInt32(), p[2].GetUInt32()); break;
                case "C": c.Counted(p[1].GetInt32(), f); f.Add(p[1].GetInt32(), -1); break;
                case "W": UniX.Go(ref c, p[1].GetUInt64(), p[2].GetUInt64()); break;
                case "N": _n[p[1].GetInt32()].Code(ref c, p[2].GetInt32(), p[3].GetInt32(), p[4].GetInt32()); break;
            }
        return 0;
    }
}
