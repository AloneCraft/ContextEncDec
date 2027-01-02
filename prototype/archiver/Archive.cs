using System.IO.Hashing;

namespace ContextEncDec.Archiver;

/// <summary>
/// 書庫を作る、一覧を見る、取り出す。並びは「一覧の Stream、区切り 1、区切り 2、…」。
/// 区切りは独立しているので、同時に展開でき、1 ファイルだけなら要る区切りだけを読む。
/// </summary>
public static class Archive
{
    public const int BlockBytes = 16 << 20;

    private sealed record Packed(Block Block, byte[] Bytes);

    public static void Pack(string target, string source)
    {
        bool single = File.Exists(source);
        string root = single ? Path.GetDirectoryName(Path.GetFullPath(source))! : Path.GetFullPath(source);
        string[] files = single ? [Path.GetFullPath(source)] : Directory.GetFiles(root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false });

        // 似たファイルを隣に置く。種類、拡張子、名前の順。
        var order = files.Select(f => (File: f, Path: Path.GetRelativePath(root, f).Replace('\\', '/'), Kind: Detect(f)))
            .OrderBy(x => x.Kind).ThenBy(x => Path.GetExtension(x.File), StringComparer.Ordinal).ThenBy(x => Path.GetFileName(x.File), StringComparer.Ordinal).ThenBy(x => x.Path, StringComparer.Ordinal).ToList();

        string work = target + ".work";
        try
        {
            var entries = new List<Entry>();
            var blocks = new List<Block>();
            using (var body = new FileStream(work, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 16))
            {
                foreach (var batch in Split(order, entries).Chunk(Environment.ProcessorCount))
                    foreach (var packed in batch.AsParallel().AsOrdered().Select(x => Compress(x.Data, x.Kind)))
                    {
                        blocks.Add(packed.Block);
                        body.Write(packed.Bytes);
                    }
                using var output = File.Create(target);
                Write(output, new Index(entries, blocks), new IndexContext());
                body.Position = 0;
                body.CopyTo(output);
            }
        }
        finally { File.Delete(work); }
    }

    /// <summary>ファイルを順に読み、種類が変わるか、いっぱいになるたびに区切る。</summary>
    private static IEnumerable<(ContentKind Kind, byte[] Data)> Split(List<(string File, string Path, ContentKind Kind)> order, List<Entry> entries)
    {
        foreach (var group in order.GroupBy(x => x.Kind))
        {
            byte[] block = new byte[BlockBytes];
            int filled = 0;
            foreach (var (file, path, _) in group)
            {
                var crc = new Crc32();
                long size = 0;
                using var input = File.OpenRead(file);
                for (int n; (n = input.Read(block, filled, BlockBytes - filled)) > 0;)
                {
                    crc.Append(block.AsSpan(filled, n));
                    filled += n;
                    size += n;
                    if (filled == BlockBytes) { yield return (group.Key, block); block = new byte[BlockBytes]; filled = 0; }
                }
                entries.Add(new Entry(path, size, File.GetLastWriteTimeUtc(file).Ticks / 10_000_000, crc.GetCurrentHashAsUInt32()));
            }
            if (filled > 0) yield return (group.Key, block[..filled]);
        }
    }

    /// <summary>種類に合う縮め方を試し、一番小さいものを選ぶ。縮まなければ、そのまま入れる。</summary>
    private static Packed Compress(byte[] data, ContentKind kind)
    {
        Method[] tries = kind switch
        {
            ContentKind.Text => [Method.Text],
            ContentKind.Table => [Method.Table, Method.Text],
            ContentKind.Code => [Method.Code, Method.Binary],
            _ => [Method.Binary],
        };
        if (!LooksPackable(data)) tries = [];
        return tries.AsParallel().AsOrdered().Select(m => Encode(data, m)).Append(new Packed(new Block(Method.Stored, data.Length, data.Length), data)).MinBy(p => p.Bytes.Length)!;
    }

    private static Packed Encode(byte[] data, Method method)
    {
        byte[] body = method switch
        {
            Method.Table => Filters.SplitColumns(data),
            Method.Code => Filters.SplitCalls(data),
            _ => data,
        };
        var output = new MemoryStream();
        Write(output, body, Model(method));
        return new Packed(new Block(method, data.Length, (int)output.Length), output.ToArray());
    }

    private static byte[] Decode(Block block, byte[] packed)
    {
        byte[] data = packed;
        if (block.Method != Method.Stored)
        {
            using var input = new MemoryStream(packed);
            data = Read(input, Model(block.Method));
            if (input.Position != input.Length) throw new InvalidDataException("区切りの後ろに、余分な中身があります。");
            if (block.Method == Method.Table) data = Filters.JoinColumns(data);
            if (block.Method == Method.Code) data = Filters.JoinCalls(data);
        }
        return data.Length == block.Size ? data : throw new InvalidDataException("区切りの大きさが違います。");
    }

    private static LzContext Model(Method method) => new(method switch
    {
        Method.Text => new Tuning(PreviousBits: 4, PlaceBits: 0),
        Method.Table => new Tuning(PreviousBits: 8, PlaceBits: 0),
        _ => new Tuning(PreviousBits: 3, PlaceBits: 2),
    });

    private static void Write<T>(Stream output, T value, ContextModel<T> model)
    {
        using var writer = new ContextStreamWriter<T>(output, model);
        writer.WriteBlock([value]);
        writer.Complete();
    }

    private static T Read<T>(Stream input, ContextModel<T> model)
    {
        var reader = new ContextStreamReader<T>(input, model);
        var values = new List<T>();
        while (reader.ReadBlock(values)) { }
        return values.Count == 1 ? values[0] : throw new InvalidDataException("塊の件数が違います。");
    }

    /// <summary>一覧だけを読む。中身は読まない。</summary>
    public static Index List(string archive)
    {
        using var input = File.OpenRead(archive);
        return ReadIndex(input);
    }

    private static Index ReadIndex(Stream input)
    {
        var index = Read(input, new IndexContext());
        Int128 files = 0, blocks = 0, packed = 0;
        foreach (var e in index.Entries) files += e.Size;
        foreach (var b in index.Blocks) { blocks += b.Size; packed += b.Packed; if (b.Size == 0) throw new InvalidDataException("空の区切りがあります。"); }
        if (files != blocks || packed != input.Length - input.Position) throw new InvalidDataException("一覧と中身の大きさが合いません。");
        return index;
    }

    /// <summary>取り出す。<paramref name="only"/> を渡すと、その 1 ファイルだけを、要る区切りだけ読んで取り出す。</summary>
    public static void Unpack(string archive, string folder, string? only = null)
    {
        string root = Path.GetFullPath(folder);
        using var input = File.OpenRead(archive);
        var index = ReadIndex(input);

        // 1 つでも外を指す名前や重なる名前があれば、何も書かずにやめる。
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var wanted = new List<(Entry Entry, string Target, long Start)>();
        long start = 0;
        foreach (var e in index.Entries)
        {
            string target = Resolve(root, e.Path);
            if (!targets.Add(target)) throw new InvalidDataException($"同じ名前のファイルが 2 つあります: {e.Path}");
            if (only == null || e.Path == only) wanted.Add((e, target, start));
            start += e.Size;
        }
        if (only != null && wanted.Count == 0) throw new FileNotFoundException($"書庫にありません: {only}");

        // 要る区切りだけを、CPU の数ずつ同時に展開する。
        var blocks = new List<(Block Block, long Start, long Offset)>();
        long at = 0, offset = input.Position;
        foreach (var b in index.Blocks)
        {
            long end = at + b.Size;
            if (only == null || wanted[0].Entry.Size > 0 && at < wanted[0].Start + wanted[0].Entry.Size && end > wanted[0].Start) blocks.Add((b, at, offset));
            at = end;
            offset += b.Packed;
        }
        using var data = Blocks(input, blocks).GetEnumerator();
        (long Start, byte[] Data) now = (0, []);
        foreach (var (entry, target, from) in wanted)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var crc = new Crc32();
            using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1))     // すでにあるファイルは上書きしない
            {
                for (long done = 0; done < entry.Size;)
                {
                    long inside = from + done - now.Start;
                    if (inside >= now.Data.Length)
                    {
                        if (!data.MoveNext()) throw new InvalidDataException("中身が足りません。");
                        now = data.Current;
                        continue;
                    }
                    var piece = now.Data.AsSpan((int)inside, (int)Math.Min(now.Data.Length - inside, entry.Size - done));
                    output.Write(piece);
                    crc.Append(piece);
                    done += piece.Length;
                }
            }
            if (crc.GetCurrentHashAsUInt32() != entry.Checksum)
            {
                File.Delete(target);                     // 壊れた中身を、正しいファイルのように残さない
                throw new InvalidDataException($"検査値が合いません: {entry.Path}");
            }
            if (entry.Modified is > 0 and < 315_537_897_600) File.SetLastWriteTimeUtc(target, new DateTime(entry.Modified * 10_000_000, DateTimeKind.Utc));
        }
    }

    private static IEnumerable<(long Start, byte[] Data)> Blocks(FileStream input, List<(Block Block, long Start, long Offset)> blocks)
    {
        foreach (var batch in blocks.Chunk(Environment.ProcessorCount))
        {
            var read = batch.Select(b =>
            {
                var packed = new byte[b.Block.Packed];
                input.Position = b.Offset;
                input.ReadExactly(packed);
                return (b.Block, b.Start, Packed: packed);
            }).ToArray();
            var result = new (long, byte[])[read.Length];
            try { Parallel.For(0, read.Length, i => result[i] = (read[i].Start, Decode(read[i].Block, read[i].Packed))); }
            catch (AggregateException e) when (e.InnerExceptions.OfType<InvalidDataException>().FirstOrDefault() is { } bad) { throw new InvalidDataException(bad.Message, e); }
            foreach (var r in result) yield return r;
        }
    }

    /// <summary>取り出す先が、指定のフォルダーの中にあることを確かめる。</summary>
    private static string Resolve(string root, string path)
    {
        if (path.Length == 0 || path.Contains('\\') || path.Contains(':') || path.Split('/').Any(s => s.Trim(' ', '.') == ""))
            throw new InvalidDataException($"使えない名前です: {path}");
        return Path.Combine(root, path);
    }

    /// <summary>圧縮済みの写真や書庫を見つける。飛び飛びに見て、どのバイトも同じくらい出ていれば縮まない。</summary>
    private static bool LooksPackable(byte[] data)
    {
        if (data.Length < 65536) return true;
        var counts = new int[256];
        int total = 0, step = Math.Max(4096, data.Length / 64);
        for (int at = 0; at + 4096 <= data.Length; at += step) { foreach (byte b in data.AsSpan(at, 4096)) counts[b]++; total += 4096; }
        double bits = 0;
        foreach (int n in counts) if (n > 0) bits -= n * Math.Log2((double)n / total);
        return bits / total < 7.95;
    }

    private static ContentKind Detect(string file)
    {
        using var input = File.OpenRead(file);
        var head = new byte[65536];
        return Detect(head.AsSpan(0, input.ReadAtLeast(head, head.Length, throwOnEndOfStream: false)));
    }

    /// <summary>名前ではなく中身の先頭から、種類を見分ける。</summary>
    internal static ContentKind Detect(ReadOnlySpan<byte> head)
    {
        if (head.StartsWith("MZ"u8) || head.StartsWith("\x7f"u8 + "ELF"u8)) return ContentKind.Code;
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
