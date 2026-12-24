p='Program.cs'; s=open(p,encoding='utf-8-sig').read()
def r(a,b):
    global s
    assert s.count(a)==1,(s.count(a),a); s=s.replace(a,b)
r("public enum Way { 一様, 木, 前の行 }","public enum Way { 一様, 木, 前の行, 組合せ, 組合せ上12けた }")
r("_tree = Flag(way == Way.木 ? 1 << _bits : 1);","_learn = way == Way.組合せ上12けた ? Math.Min(12, _bits) : _bits; _tree = Flag(way is Way.一様 or Way.前の行 ? 1 : 1 << _learn);")
r("readonly int _bits;","readonly int _bits, _learn;")
r("        if (_way == Way.木)\n        {\n            int p = 0;","        if (_way == Way.木) return Tree(ref c, v);\n        return Move(ref c, v);\n    }\n    int Tree<TC>(ref TC c, int v) where TC : struct, IContextCoder, allows ref struct\n    {\n            int count = _parents.Length, p = 0;")
r("            for (int at = _bits - 1; at >= 0; at--)","            int low = _bits - _learn;\n            for (int at = _bits - 1; at >= low; at--)")
r("            return p;\n        }\n        int prev","            // 残りの下位は学習せず、範囲だけを使う\n            if (low > 0) { int from = p << low; p = from + (int)c.Uniform((uint)(v - from), (uint)Math.Min(1 << low, count - from)); }\n            return p;\n    }\n    int Move<TC>(ref TC c, int v) where TC : struct, IContextCoder, allows ref struct\n    {\n        int count = _parents.Length;\n        int prev")
r("move == 1 ? prev + 1 : (int)c.Uniform((uint)v, (uint)count);","move == 1 ? prev + 1 : _way == Way.前の行 ? (int)c.Uniform((uint)v, (uint)count) : Tree(ref c, v);")
open(p,'w',encoding='utf-8').write(s)
