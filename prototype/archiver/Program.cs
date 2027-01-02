using System.Diagnostics;
using ContextEncDec.Archiver;

try
{
    var clock = Stopwatch.StartNew();
    switch (args)
    {
        case ["pack", var target, var source]:
            Archive.Pack(target, source);
            Console.WriteLine($"{new FileInfo(target).Length:N0} バイト、{clock.Elapsed.TotalSeconds:F1} 秒");
            return 0;
        case ["list", var archive]:
            foreach (var e in Archive.List(archive)) Console.WriteLine($"{e.Size,14:N0}  {new DateTime(e.Modified * 10_000_000, DateTimeKind.Utc):yyyy-MM-dd HH:mm:ss}  {e.Kind,-6}  {e.Path}");
            return 0;
        case ["unpack", var archive, var folder]:
            Archive.Unpack(archive, folder);
            Console.WriteLine($"取り出しました。{clock.Elapsed.TotalSeconds:F1} 秒");
            return 0;
        default:
            Console.Error.WriteLine("使い方: archiver pack <書庫> <ファイルかフォルダー> | list <書庫> | unpack <書庫> <フォルダー>");
            return 2;
    }
}
catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}
