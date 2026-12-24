using System.Buffers;
using ContextEncDec;
public static class PriorTest
{
    static double Eval<T, TM>(List<T>[] messages, ListContext<T, TM> m) where TM : ContextModel<T>, new() { long total = 0; int items = 0; foreach (var x in messages) { total += ContextCoder.Encode(x, m).Length; items += x.Count; } return total / (double)messages.Length; }
    static void Train<T, TM, TC>(ref TC c, List<T>[] messages, ListContext<T, TM> m) where TM : ContextModel<T>, new() where TC : struct, IContextCoder, allows ref struct { foreach (var x in messages) { m.NextMessage(); m.Code(ref c, x); } }
    static void One<T, TM>(string name, List<T> all, int n, int block = 500) where TM : ContextModel<T>, new()
    {
        var train = new List<List<T>>(); var test = new List<List<T>>();
        for (int b = 0; b * block + block <= all.Count; b++) { var t = b % 2 == 0 ? train : test; for (int i = 0; i + n <= block; i += n) t.Add(all.GetRange(b * block + i, n)); }
        var tr = train.ToArray(); var r = new Random(1); var te = test.OrderBy(_ => r.Next()).Take(Math.Max(200, 4000 / n)).ToArray();
        Console.Write($"{name} {n,4}件/通: 学習なし {Eval(te, new ListContext<T, TM>()),7:F1} |");
        foreach (int cap in new[] { 0, 3, 14 }) { var m = new ListContext<T, TM>(); var w = new ArrayBufferWriter<byte>(); var e = new RangeEncoder<BufferSink<ArrayBufferWriter<byte>>>(new(ref w)); Train(ref e, tr, m); ContextModel.Cap = cap; m.Freeze(); Console.Write($" 状態{cap,2}: {Eval(te, m),7:F1}"); }
        Console.Write(" |");
        foreach (int n0 in new[] { 0, 1, 3, 7, 14, 31 }) { var m = new ListContext<T, TM>(); var c = new CountingCoder(); ContextModel.Counting = true; Train(ref c, tr, m); ContextModel.Counting = false; m.FreezeFromCounts(n0); Console.Write($" 件数{n0,2}: {Eval(te, m),7:F1}"); }
        Console.WriteLine();
    }
    public static void Run()
    {
        var files = new DirectoryInfo(@"C:\Program Files\dotnet").EnumerateFiles("*", SearchOption.AllDirectories).OrderBy(f => f.DirectoryName, StringComparer.Ordinal).ThenBy(f => f.Name, StringComparer.Ordinal).Where(f => f.FullName.All(ch => ch < 256))
            .Select(f => new FileEntry { Directory = f.DirectoryName!, Name = Path.GetFileNameWithoutExtension(f.Name), Extension = f.Extension, Length = f.Length, Modified = new DateTimeOffset(f.LastWriteTimeUtc).ToUnixTimeSeconds() }).ToList();
        Console.WriteLine($"実データ {files.Count} 件。値は 1 通の平均バイト数");
        foreach (int n in new[] { 1, 5, 20, 100 }) One<FileEntry, FileNumbers>("実データ(数値と拡張子)", files, n);
        foreach (int n in new[] { 1, 5, 20, 100 }) One<FileEntry, FileMatch>("実データ(全項目)      ", files, n);
        var o = OrderData.Make(40_000, 1); foreach (int n in new[] { 1, 5, 20, 100 }) One<Order, OrderContext>("人工の注文データ      ", o, n);
    }
}
/// 文字列の辞書の影響を除き、確率の出発点だけを比べる
public sealed class FileNumbers : ContextModel<FileEntry>
{
    static readonly string[] Ext = [".dll", ".xml", ".json", ".cs", ".txt", ".targets", ".props", ".resx", ".exe", ".png", ".md", ".ico", ".nupkg", ".vb"];
    private readonly SymbolModel _ext; private readonly FlagModel _same; private readonly IntModel _length, _time; private int _prevExt = 15; private string _prevDir = ""; private long _prevTime;
    public FileNumbers() { _ext = Symbols(15, 16); _same = Flag(16); _length = Integer(15); _time = Integer(2); }
    protected override void OnReset() { _prevExt = 15; _prevTime = 0; _prevDir = ""; }
    public override FileEntry Code<TC>(ref TC c, FileEntry v)
    {
        int at = Array.IndexOf(Ext, v.Extension); int e = _ext.Code(ref c, at < 0 ? 14 : at, _prevExt);
        bool same = _same.Code(ref c, v.Directory == _prevDir, _prevExt); long len = (long)_length.Code(ref c, (ulong)v.Length, e);
        long time = _prevTime + _time.CodeSigned(ref c, v.Modified - _prevTime, same ? 1 : 0); _prevExt = e; _prevTime = time; _prevDir = v.Directory; return v;
    }
}
