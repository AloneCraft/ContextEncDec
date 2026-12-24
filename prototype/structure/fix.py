s=open('Program.cs',encoding='utf-8').read()
a=s.index('public sealed class Lines('); b=s.index('public sealed class Guess')
s=s[:a]+'''public sealed class Lines : Column
{
    readonly List<(int o, int line, int p, int q, int price, int total)> _rows; readonly int _way; readonly IntModel _i;
    public Lines(List<(int o, int line, int p, int q, int price, int total)> rows, int way) { _rows = rows; _way = way; _i = Integer(); }
    public override int Code<TC>(ref TC c, int _)
    {
        int prevO = -1, prev = 0;
        foreach (var r in _rows) { int guess = _way == 0 ? 0 : r.o == prevO ? prev + 1 : 1; int x = guess + (int)_i.CodeSigned(ref c, TC.IsDecoding ? 0 : r.line - guess); Same<TC>(x == r.line); prevO = r.o; prev = x; }
        return 0;
    }
}
'''+s[b:]
open('Program.cs','w',encoding='utf-8').write(s)
