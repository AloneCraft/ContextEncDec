using System.IO.Pipes;
using System.Security.Principal;

namespace ContextEncDec.Archiver.Windows;

/// <summary>
/// エクスプローラーは、いくつも選んで右クリックすると、1 個ずつ別々にこのプログラムを起動する。
/// 最初の 1 つが残りの分を受け取り、まとめて 1 つの書庫にする。
/// </summary>
internal static class Gather
{
    private static readonly TimeSpan s_quiet = TimeSpan.FromMilliseconds(800);     // これだけ新しい知らせがなければ、そろったとみなす

    /// <returns>まとめ役なら全部のパス。ほかに任せたら null。</returns>
    public static List<string>? All(string[] mine)
    {
        string id = "ContextArchiver.Pack." + WindowsIdentity.GetCurrent().User;
        using var leader = new Mutex(false, @"Local\" + id);
        for (; ; )
        {
            bool first;
            try { first = leader.WaitOne(0); }
            catch (AbandonedMutexException) { first = true; }
            if (first)
            {
                try { return Collect(id, mine); }
                finally { leader.ReleaseMutex(); }
            }
            if (Send(id, mine)) return null;
            // まとめ役がちょうど締め切ったところ。次のまとめ役になるか、次のまとめ役に渡す。
        }
    }

    private static List<string> Collect(string id, string[] mine)
    {
        var all = new List<string>(mine);
        while (true)
        {
            using var pipe = new NamedPipeServerStream(id, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            using var wait = new CancellationTokenSource(s_quiet);
            try { pipe.WaitForConnectionAsync(wait.Token).GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { return [.. all.Distinct(StringComparer.OrdinalIgnoreCase)]; }
            try
            {
                var reader = new BinaryReader(pipe);
                int count = reader.ReadInt32();
                var got = new List<string>();
                for (int i = 0; i < count; i++) got.Add(reader.ReadString());
                pipe.WriteByte(1);                       // 受け取った印。届かなければ、相手は自分で続ける
                pipe.Flush();
                pipe.WaitForPipeDrain();
                all.AddRange(got);
            }
            catch (IOException) { }
        }
    }

    private static bool Send(string id, string[] mine)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", id, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            pipe.Connect(300);
            var writer = new BinaryWriter(pipe);
            writer.Write(mine.Length);
            foreach (string path in mine) writer.Write(path);
            writer.Flush();
            return pipe.ReadByte() == 1;
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException) { Thread.Sleep(20); return false; }
    }
}
