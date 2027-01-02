namespace ContextEncDec.Archiver;

/// <summary>Windows が「インターネットから来た」と付ける印。書庫に付いていれば、取り出したファイルにも付け、警告が消えないようにする。</summary>
internal static class WebMark
{
    private const string Stream = ":Zone.Identifier";

    public static byte[]? Read(string archive)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try { return File.ReadAllBytes(Path.GetFullPath(archive) + Stream); }
        catch (IOException) { return null; }             // 印がないか、FAT のように印を持てないドライブ
    }

    public static void Write(string file, byte[]? mark)
    {
        if (mark == null) return;
        try { File.WriteAllBytes(file + Stream, mark); }
        catch (IOException) { }
    }
}
