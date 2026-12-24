using ContextEncDec;
var g = new Random(5); double Pow(double e) => Math.Pow(g.NextDouble(), e);
int[] Make(int n, Func<int, int> f) => [.. Enumerable.Range(0, n).Select(f)];
int[] Ids<T>(IEnumerable<T> v) where T : notnull { var a = v.ToArray(); var u = a.Distinct().Order().Select((x, i) => (x, i)).ToDictionary(x => x.x, x => x.i); return [.. a.Select(x => u[x])]; }
var sets = new List<(string, int[])>();
foreach (int n in new[] { 200, 20000, 200000 }) sets.Add(($"偏りなし 47種 {n:N0}行", Make(n, _ => g.Next(47))));
foreach (int n in new[] { 200, 2000, 20000, 200000 }) sets.Add(($"偏りあり 1000種 {n:N0}行", Make(n, _ => (int)(1000 * Pow(2)))));
var files = new DirectoryInfo(@"C:\Program Files\dotnet").EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).OrderBy(f => f.FullName, StringComparer.Ordinal).Take(60000).ToArray();
sets.Add(("実データ 拡張子", Ids(files.Select(f => f.Extension)))); sets.Add(("実データ フォルダー", Ids(files.Select(f => f.DirectoryName!)))); sets.Add(("実データ ファイル名", Ids(files.Select(f => f.Name)))); sets.Add(("実データ 大きさ", Ids(files.Select(f => f.Length))));
{ var r = new Random(1); for (int t = 0; t < 400; t++) { int k = r.Next(1, 40); var c = Enumerable.Range(0, k).Select(_ => 1 + (r.Next(3) == 0 ? r.Next(100000) : r.Next(3))).ToArray(); for (int w = 0; w < 3; w++) { var m = new TableOf(c, w); ContextCoder.Decode(ContextCoder.Encode(0, m), m); } } Console.WriteLine("往復 合格(1〜39 種類、400 通り)"); }
double Lg(double n) { double s = 0; if (n < 200000) { for (int i = 2; i <= n; i++) s += Math.Log2(i); return s; } return (n * Math.Log(n) - n + 0.5 * Math.Log(2 * Math.PI * n) + 1 / (12 * n)) / Math.Log(2); }
Console.WriteLine($"{"回数の表の大きさ(バイト)",-24}{"種類",8}{"行数",9}{"1つずつ整数",11}{"半分ずつ公平",11}{"半分ずつ学習",11}{"全部の並びを公平(計算値)",16}{"番号の本体",13}");
foreach (var (n, raw) in sets)
{
    var v = Ids(raw); var c = new int[v.Max() + 1]; foreach (int x in v) c[x]++; int k = c.Length; double S = v.Length - k;
    var size = Enumerable.Range(0, 3).Select(w => ContextCoder.Encode(0, new TableOf(c, w)).Length).ToArray();
    Console.WriteLine($"{n,-28}{k,8:N0}{v.Length,10:N0}{size[0],12:N0}{size[1],14:N0}{size[2],14:N0}{(Lg(S + k - 1) - Lg(k - 1) - Lg(S)) / 8,18:N0}{(Lg(v.Length) - c.Sum(x => Lg(x))) / 8,18:N0}");
}
public sealed class TableOf : ContextModel<int>
{
    readonly int[] _c; readonly int _way; readonly IntModel _i, _n; readonly SymbolModel _bin;
    public TableOf(int[] c, int way) { _c = c; _way = way; _i = Integer(); _n = Integer(); _bin = Symbols(16, 16); }
    public override int Code<TC>(ref TC c, int _)
    {
        int k = _c.Length; var o = new int[k]; if (_way == 0) { for (int i = 0; i < k; i++) o[i] = 1 + (int)_i.Code(ref c, TC.IsDecoding ? 0 : (ulong)(_c[i] - 1)); }
        else { var sum = new long[k + 1]; if (!TC.IsDecoding) for (int i = 0; i < k; i++) sum[i + 1] = sum[i] + _c[i] - 1; long total = (long)_n.Code(ref c, TC.IsDecoding ? 0 : (ulong)sum[k]); Half(ref c, sum, o, 0, k, total); }
        if (TC.IsDecoding && !o.AsSpan().SequenceEqual(_c)) throw new Exception("違う"); return 0;
    }
    // [a, b) の回数の合計 total がわかっている。左半分の合計だけを 0〜total の範囲で書く
    void Half<TC>(ref TC c, long[] sum, int[] o, int a, int b, long total) where TC : struct, IContextCoder, allows ref struct
    {
        if (b - a == 1) { o[a] = (int)total + 1; return; }
        if (total == 0) { for (int i = a; i < b; i++) o[i] = 1; return; }
        int m = (a + b) / 2; long left = TC.IsDecoding ? 0 : sum[m] - sum[a];
        if (_way == 1) left = c.Uniform((uint)left, (uint)(total + 1));
        else
        {
            long n = total + 1; int depth = Math.Min(7, System.Numerics.BitOperations.Log2((uint)(b - a)));
            if (n <= 16) left = _bin.Code(ref c, (int)left, (int)Math.Min(n - 2, 7) + 8);
            else { int bin = _bin.Code(ref c, (int)(left * 16 / n), depth); long from = (bin * n + 15) / 16, to = ((bin + 1) * n + 15) / 16; left = from + c.Uniform((uint)(left - from), (uint)(to - from)); }
            if (left > total) throw new InvalidDataException();
        }
        Half(ref c, sum, o, a, m, left); Half(ref c, sum, o, m, b, total - left);
    }
}
