using System.Diagnostics; using ContextEncDec;
var g = new Random(5); double Pow(double e) => Math.Pow(g.NextDouble(), e);
int[] Make(int n, Func<int, int> f) => [.. Enumerable.Range(0, n).Select(f)];
var sets = new List<(string, int[])>();
foreach (int n in new[] { 200, 2000, 20000, 200000 }) sets.Add(($"人工 偏りなし 47種 {n:N0}行", Make(n, _ => g.Next(47))));
foreach (int n in new[] { 200, 2000, 20000, 200000 }) sets.Add(($"人工 偏りあり 1000種 {n:N0}行", Make(n, _ => (int)(1000 * Pow(2)))));
sets.Add(("人工 とても偏る 5種 200,000行", Make(200000, _ => g.Next(100) < 95 ? 0 : g.Next(1, 5))));
sets.Add(("人工 時期で入れ替わる 200種 200,000行", Make(200000, i => (i / 5000 * 7 + (int)(20 * Pow(2))) % 200)));
var files = new DirectoryInfo(@"C:\Program Files\dotnet").EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).OrderBy(f => f.FullName, StringComparer.Ordinal).Take(60000).ToArray();
int[] Ids<T>(IEnumerable<T> v) where T : notnull { var a = v.ToArray(); var u = a.Distinct().Order().Select((x, i) => (x, i)).ToDictionary(x => x.x, x => x.i); return [.. a.Select(x => u[x])]; }
var shuffled = files.ToArray(); g.Shuffle(shuffled);
sets.Add(($"実データ 拡張子(パス順)", Ids(files.Select(f => f.Extension)))); sets.Add(("実データ 拡張子(順不同)", Ids(shuffled.Select(f => f.Extension))));
sets.Add(("実データ フォルダー(パス順)", Ids(files.Select(f => f.DirectoryName!)))); sets.Add(("実データ フォルダー(順不同)", Ids(shuffled.Select(f => f.DirectoryName!))));
sets.Add(("実データ ファイル名(順不同)", Ids(shuffled.Select(f => f.Name)))); sets.Add(("実データ 大きさ(順不同)", Ids(shuffled.Select(f => f.Length))));
string[] names = ["公平", "確率表(回数)", "表+減らす", "回数で学ぶ", "Frequent", "Runs", "回数表だけ"];
Console.WriteLine("ビット/行(回数の表を含む。値の一覧そのものは含まない)");
Console.WriteLine($"{"列",-34}{"種類",7}" + string.Concat(names.Select(x => $"{x,12}")));
foreach (var (n, raw) in sets)
{
    var v = Ids(raw); int k = v.Max() + 1; string line = $"{n,-34}{k,7:N0}";
    for (int way = 0; way < 7; way++) { var m = new Dict(v, k, way); var b = ContextCoder.Encode(0, m); if (way < 6) ContextCoder.Decode(b, m); line += $"{b.Length * 8.0 / v.Length,12:F3}"; }
    Console.WriteLine(line);
}
Console.WriteLine("時間(ns/行、3回の最短。混んだ環境の参考値)");
foreach (var (n, raw) in sets.Where(x => x.Item2.Length >= 50000).Take(3))
{
    var v = Ids(raw); int k = v.Max() + 1; string line = $"{n,-34}";
    for (int way = 0; way < 6; way++) { var m = new Dict(v, k, way); double e = 1e9, d = 1e9; for (int i = 0; i < 3; i++) { var t = Stopwatch.StartNew(); var b = ContextCoder.Encode(0, m); e = Math.Min(e, t.Elapsed.TotalNanoseconds / v.Length); t.Restart(); ContextCoder.Decode(b, m); d = Math.Min(d, t.Elapsed.TotalNanoseconds / v.Length); } line += $"  {names[way]} {e:F0}/{d:F0}"; }
    Console.WriteLine(line);
}
public sealed class Dict : ContextModel<int>
{
    readonly int[] _v; readonly int _k, _way; readonly IntModel _count; readonly NumberModel _number;
    public Dict(int[] v, int k, int way) { _v = v; _k = k; _way = way; _count = Integer(); _number = Number(way == 0 ? NumberStyle.Even : way == 5 ? NumberStyle.Runs : NumberStyle.Frequent, learnedBits: 16); }
    public override int Code<TC>(ref TC c, int _)
    {
        Fenwick? f = null;
        if (_way is 1 or 2 or 6) { var n = new int[_k]; if (!TC.IsDecoding) foreach (int x in _v) n[x]++; for (int i = 0; i < _k; i++) n[i] = 1 + (int)_count.Code(ref c, TC.IsDecoding ? 0 : (ulong)(n[i] - 1)); if (_way == 6) return 0; f = new(n); }
        else if (_way == 3) { var n = new int[_k]; Array.Fill(n, 1); f = new(n); }
        foreach (int x in _v)
        {
            int y; if (f is null) y = _number.Code(ref c, TC.IsDecoding ? 0 : x, _k); else { y = c.Counted(TC.IsDecoding ? 0 : x, f); if (_way == 2) f.Add(y, -1); else if (_way == 3) f.Add(y, 1); }
            if (TC.IsDecoding && y != x) throw new Exception("復号の結果が違う");
        }
        return 0;
    }
}
