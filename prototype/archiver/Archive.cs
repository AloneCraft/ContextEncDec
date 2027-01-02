using System.IO.Hashing;

namespace ContextEncDec.Archiver;

/// <summary>書庫を作る、一覧を見る、取り出す。入れ物と検査値は、<see cref="ContextStreamWriter{T}"/> に任せる。</summary>
public static class Archive
{
    private const int ChunkBytes = 1 << 20;

    public static void Pack(string target, string source)
    {
        bool single = File.Exists(source);
        string root = single ? Path.GetDirectoryName(Path.GetFullPath(source))! : Path.GetFullPath(source);
        string[] files = single ? [Path.GetFullPath(source)] : Directory.GetFiles(root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false });

        // 似たファイルを隣に置く。種類、拡張子、名前の順。
        var items = files.Select(f =>
        {
            byte[] data = File.ReadAllBytes(f);
            return (File: f, Entry: new Entry(Path.GetRelativePath(root, f).Replace('\\', '/'), data.Length, File.GetLastWriteTimeUtc(f).Ticks / 10_000_000, Crc(data), Detect(data)));
        }).OrderBy(x => x.Entry.Kind).ThenBy(x => Path.GetExtension(x.File), StringComparer.Ordinal).ThenBy(x => Path.GetFileName(x.File), StringComparer.Ordinal).ThenBy(x => x.Entry.Path, StringComparer.Ordinal).ToList();

        using var output = File.Create(target);
        using var writer = new ContextStreamWriter<Part>(output, new PartContext());
        writer.WriteBlock([new Part([.. items.Select(x => x.Entry)], default, [])]);
        foreach (var group in items.GroupBy(x => x.Entry.Kind))
        {
            var chunk = new MemoryStream();
            foreach (var (file, entry) in group)
            {
                byte[] data = File.ReadAllBytes(file);
                if (data.Length != entry.Size || Crc(data) != entry.Checksum) throw new IOException($"作業中に変わりました: {entry.Path}");
                for (int at = 0; at < data.Length;)
                {
                    int n = Math.Min(data.Length - at, ChunkBytes - (int)chunk.Length);
                    chunk.Write(data, at, n);
                    at += n;
                    if (chunk.Length == ChunkBytes) Flush();
                }
            }
            if (chunk.Length > 0) Flush();
            void Flush() { writer.WriteBlock([new Part(null, group.Key, chunk.ToArray())]); chunk.SetLength(0); }
        }
        writer.Complete();
    }

    /// <summary>一覧だけを読む。中身は復号しない。</summary>
    public static List<Entry> List(string archive)
    {
        using var input = File.OpenRead(archive);
        return ReadList(new ContextStreamReader<Part>(input, new PartContext()));
    }

    public static void Unpack(string archive, string folder)
    {
        string root = Path.GetFullPath(folder);
        using var input = File.OpenRead(archive);
        var reader = new ContextStreamReader<Part>(input, new PartContext());
        var entries = ReadList(reader);
        var targets = entries.ConvertAll(e => Resolve(root, e.Path));     // 1 つでも外を指していたら、何も書かずにやめる
        if (targets.Distinct(StringComparer.OrdinalIgnoreCase).Count() != targets.Count) throw new InvalidDataException("同じ名前のファイルが 2 つあります。");

        byte[] data = [];
        int at = 0;
        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            Directory.CreateDirectory(Path.GetDirectoryName(targets[i])!);
            var crc = new Crc32();
            using (var output = new FileStream(targets[i], FileMode.CreateNew))     // すでにあるファイルは上書きしない
            {
                for (long left = entry.Size; left > 0;)
                {
                    if (at == data.Length)
                    {
                        var part = Next(reader) ?? throw new InvalidDataException("中身が足りません。");
                        if (part.Entries != null || part.Kind != entry.Kind || part.Data.Length == 0) throw new InvalidDataException("塊の種類が違います。");
                        (data, at) = (part.Data, 0);
                    }
                    int n = (int)Math.Min(left, data.Length - at);
                    output.Write(data, at, n);
                    crc.Append(data.AsSpan(at, n));
                    at += n;
                    left -= n;
                }
            }
            if (crc.GetCurrentHashAsUInt32() != entry.Checksum) throw new InvalidDataException($"検査値が合いません: {entry.Path}");
            File.SetLastWriteTimeUtc(targets[i], new DateTime(entry.Modified * 10_000_000, DateTimeKind.Utc));
        }
        if (at != data.Length || Next(reader) != null) throw new InvalidDataException("余分な中身があります。");
    }

    private static List<Entry> ReadList(ContextStreamReader<Part> reader) =>
        Next(reader)?.Entries ?? throw new InvalidDataException("先頭に一覧がありません。");

    private static Part? Next(ContextStreamReader<Part> reader)
    {
        var parts = new List<Part>();
        if (!reader.ReadBlock(parts)) return null;
        return parts.Count == 1 ? parts[0] : throw new InvalidDataException("1 塊の件数が違います。");
    }

    /// <summary>取り出す先が、指定のフォルダーの中にあることを確かめる。</summary>
    private static string Resolve(string root, string path)
    {
        if (path.Length == 0 || path.Contains('\\') || path.Contains(':') || path.Split('/').Any(s => s is "" or "." or ".."))
            throw new InvalidDataException($"使えない名前です: {path}");
        return Path.Combine(root, path);
    }

    private static uint Crc(byte[] data) => Crc32.HashToUInt32(data);

    /// <summary>名前ではなく中身の先頭から、種類を見分ける。</summary>
    internal static ContentKind Detect(ReadOnlySpan<byte> data)
    {
        var head = data[..Math.Min(data.Length, 65536)];
        if (head.Contains((byte)0)) return ContentKind.Binary;
        int control = 0;
        foreach (byte b in head) if (b < 32 && b is not (9 or 10 or 13)) control++;
        if (control > head.Length / 50) return ContentKind.Binary;

        // 区切りの数が、ほとんどの行でそろっていれば表とみなす。
        int rows = 0, same = 0, expected = -1;
        while (rows < 200 && head.IndexOf((byte)'\n') is int end and >= 0)
        {
            int n = head[..end].Count((byte)',') + head[..end].Count((byte)'\t');
            if (expected < 0) expected = n;
            if (n == expected) same++;
            rows++;
            head = head[(end + 1)..];
        }
        return rows >= 8 && expected >= 1 && same * 10 >= rows * 9 ? ContentKind.Table : ContentKind.Text;
    }
}
