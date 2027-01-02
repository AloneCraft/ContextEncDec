using System.Diagnostics;
using ContextEncDec.Archiver;

try
{
    var clock = Stopwatch.StartNew();
    switch (args)
    {
        case ["pack", var target, .. { Length: > 0 } sources]:
            foreach (string link in Archive.Pack(target, sources)) Console.Error.WriteLine($"リンクなので入れませんでした: {link}");
            Console.WriteLine($"{new FileInfo(target).Length:N0} バイト、{clock.Elapsed.TotalSeconds:F2} 秒");
            return 0;
        case ["list", var archive]:
            var index = Archive.List(archive);
            foreach (var e in index.Entries) Console.WriteLine($"{e.Size,14:N0}  {e.Path}");
            foreach (var g in index.Blocks.GroupBy(b => b.Method)) Console.WriteLine($"[{g.Key}] {g.Count()} 区切り、{g.Sum(b => (long)b.Size):N0} → {g.Sum(b => (long)b.Packed):N0} バイト");
            return 0;
        case ["unpack", var archive, var folder]:
            Archive.Unpack(archive, folder);
            Console.WriteLine($"取り出しました。{clock.Elapsed.TotalSeconds:F2} 秒");
            return 0;
        case ["unpack", var archive, var folder, var only]:
            Archive.Unpack(archive, folder, e => FolderView.Contains([only], e.Path));
            Console.WriteLine($"取り出しました。{clock.Elapsed.TotalSeconds:F2} 秒");
            return 0;
        default:
            Console.Error.WriteLine("使い方: ced pack <書庫> <ファイルかフォルダー>... | list <書庫> | unpack <書庫> <フォルダー> [取り出すファイルか、フォルダー/]");
            return 2;
    }
}
catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}
