import re
p='lib/Coder.cs'; s=open(p,encoding='utf-8-sig').read()
def r(a,b,n=1):
    global s
    assert s.count(a)>=1,a; s=s.replace(a,b,n)
r("    uint Raw(uint value, int bits);\n","    uint Raw(uint value, int bits);\n    /// <summary>0〜n-1 の値を、どれも同じ出やすさとして書く。</summary>\n    uint Uniform(uint value, uint n);\n")
r("    /// <summary>最短のバイト数で閉じる。","""    public uint Uniform(uint value, uint n)
    {
        if (n <= 65536) { if (n > 1) Step(value, n); return value; }
        uint high = value >> 16, last = (n - 1) >> 16;
        Step(high, last + 1); Step(value & 65535, high == last ? ((n - 1) & 65535) + 1 : 65536);
        return value;
    }
    private void Step(uint v, uint n) { ulong r = _range / n; Narrow(r * v, r); }

    /// <summary>最短のバイト数で閉じる。""")
r("    /// <summary>実際に使ったバイト数。","""    public uint Uniform(uint _, uint n)
    {
        if (n <= 65536) return n > 1 ? Step(n) : 0;
        uint last = (n - 1) >> 16, high = Step(last + 1);
        return (high << 16) | Step(high == last ? ((n - 1) & 65535) + 1 : 65536);
    }
    private uint Step(uint n) { ulong r = _range / n; uint v = (uint)Math.Min(_code / r, n - 1); Narrow(r * v, r); return v; }

    /// <summary>実際に使ったバイト数。""")
i=s.index('public struct CostCoder'); h,t=s[:i],s[i:]
t=t.replace("    public readonly void Exit() { }\n","    public readonly void Exit() { }\n    public uint Uniform(uint value, uint n) { Bits += Math.Log2(n); return value; }\n",1)
k=t.index('internal struct CountingCoder'); a,b=t[:k],t[k:]
b=re.sub(r'\{','{\n    public readonly uint Uniform(uint value, uint n) => value;',b,count=1)
open(p,'w',encoding='utf-8').write(h+a+b)
