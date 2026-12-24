p='lib/Coder.cs'; s=open(p,encoding='utf-8-sig').read()
def r(a,b,n=1):
    global s
    assert a in s,a; s=s.replace(a,b,n)
r("    uint Uniform(uint value, uint n);\n","    uint Uniform(uint value, uint n);\n    /// 出た回数の表で書く。表は両側で同じ状態にしておく\n    int Counted(int value, Fenwick f);\n")
r("    public uint Uniform(uint value, uint n)\n","    public int Counted(int v, Fenwick f) { ulong r = _range / (ulong)f.Total; Narrow(r * (ulong)f.Before(v), r * (ulong)f.Get(v)); return v; }\n    public uint Uniform(uint value, uint n)\n")
r("    public uint Uniform(uint _, uint n)\n","    public int Counted(int _, Fenwick f) { ulong r = _range / (ulong)f.Total; long q = (long)Math.Min(_code / r, (ulong)f.Total - 1); int v = f.Find(q); Narrow(r * (ulong)f.Before(v), r * (ulong)f.Get(v)); return v; }\n    public uint Uniform(uint _, uint n)\n")
r("    public uint Uniform(uint value, uint n) { Bits += Math.Log2(n); return value; }","    public uint Uniform(uint value, uint n) { Bits += Math.Log2(n); return value; }\n    public int Counted(int v, Fenwick f) { Bits -= Math.Log2((double)f.Get(v) / f.Total); return v; }")
r("    public readonly uint Uniform(uint value, uint n) => value;","    public readonly uint Uniform(uint value, uint n) => value;\n    public readonly int Counted(int v, Fenwick f) => v;")
open(p,'w',encoding='utf-8').write(s)
h=open('lib/Host.cs',encoding='utf-8').read(); h=h.replace("    public uint Uniform(uint v, uint n) => Inner.Uniform(v, n);","    public uint Uniform(uint v, uint n) => Inner.Uniform(v, n);\n    public int Counted(int v, Fenwick f) => Inner.Counted(v, f);"); open('lib/Host.cs','w',encoding='utf-8').write(h)
