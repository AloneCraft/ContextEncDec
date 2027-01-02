using System.IO.Hashing;

namespace ContextEncDec.Archiver;

/// <summary>
/// 書庫を作る、一覧を見る、取り出す。並びは「見出し、一覧、区切り 1、区切り 2、…」(FORMAT.md)。
/// 区切りは独立しているので、同時に展開でき、1 ファイルだけなら要る区切りだけを読む。
/// </summary>
public static class Archive
{
    public const int BlockBytes = 16 << 20;

    private sealed record Packed(Block Block, byte[] Bytes);

    private sealed record Source(string File, string Path, ContentKind Kind, long Size, long Modified, EntryAttributes Attributes);

    /// <summary>同時に縮める区切りの数。1 区切りで 250 MB ほど使うので、メモリからも上限を決める。</summary>
    private static int Workers => (int)Math.Clamp(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 3 / (250L << 20), 1, Environment.ProcessorCount);

    /// <summary>選んだファイルとフォルダーを 1 つの書庫にする。途中でやめたら、作りかけは残さない。</summary>
    /// <returns>入れなかったリンクの一覧。</returns>
    public static List<string> Pack(string target, IReadOnlyList<string> sources, IProgress<ArchiveProgress>? progress = null, CancellationToken cancel = default)
    {
        target = Path.GetFullPath(target);
        if (File.Exists(target)) throw new IOException($"同じ名前のファイルがあります: {target}");
        var meter = new Meter(progress, cancel) { Text = "ファイルを調べています" };
        meter.Start(1);
        var entries = new List<Entry>();
        var links = new List<string>();
        var files = Collect(sources, entries, links, cancel);

        // 似たファイルを隣に置く。種類、拡張子、名前の順。
        var order = files.OrderBy(x => x.Kind).ThenBy(x => Path.GetExtension(x.File), StringComparer.Ordinal)
            .ThenBy(x => Path.GetFileName(x.File), StringComparer.Ordinal).ThenBy(x => x.Path, StringComparer.Ordinal).ToList();
        meter.Text = "圧縮しています";
        meter.Start(order.Sum(x => x.Size * Tries(x.Kind).Length));

        string body = $"{target}.{Guid.NewGuid():N}.work", part = $"{target}.{Guid.NewGuid():N}.part";
        try
        {
            var blocks = new List<Block>();
            using (var work = new FileStream(body, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 16))
            {
                // 先頭の区切りから順に書きながら、空いた分だけ次の区切りを始める。
                int workers = Workers;
                long count = order.GroupBy(x => x.Kind).Sum(g => (g.Sum(x => x.Size) + BlockBytes - 1) / BlockBytes);
                bool ahead = Math.Min(workers, count) * 2 <= Environment.ProcessorCount;
                var running = new Queue<Task<Packed>>();
                try
                {
                    foreach (var (kind, data) in Split(order, entries))
                    {
                        while (running.Count(t => !t.IsCompleted) >= workers || running.Count >= workers * 4) Put();
                        running.Enqueue(Task.Factory.StartNew(() => Compress(data, kind, ahead, meter), TaskCreationOptions.LongRunning));
                    }
                    while (running.Count > 0) Put();
                }
                catch
                {
                    meter.Stop();                        // ほかの区切りも止めてから、片付ける
                    foreach (var t in running) try { t.Wait(CancellationToken.None); } catch (AggregateException) { }
                    throw;
                }
                void Put()
                {
                    var packed = running.Dequeue().GetAwaiter().GetResult();
                    blocks.Add(packed.Block);
                    work.Write(packed.Bytes);
                }
                using var output = new FileStream(part, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 16);
                Format.WriteHead(output, new Index(entries, blocks));
                work.Position = 0;
                work.CopyTo(output);
                output.Position = 0;
                if (!Format.ReadHead(output).Entries.SequenceEqual(entries)) throw new InvalidDataException("一覧を正しく書けませんでした。");
                output.Flush(flushToDisk: true);
            }
            cancel.ThrowIfCancellationRequested();
            File.Move(part, target);
        }
        finally { File.Delete(body); File.Delete(part); }
        progress?.Report(new(1, "終わりました"));
        return links;
    }

    /// <summary>選んだものの中をすべてたどる。リンクは、輪になることがあるので入れない。</summary>
    private static List<Source> Collect(IReadOnlyList<string> sources, List<Entry> entries, List<string> links, CancellationToken cancel)
    {
        var files = new List<Source>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var all = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false };
        foreach (string source in sources)
        {
            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
            FileSystemInfo top = Directory.Exists(full) ? new DirectoryInfo(full) : new FileInfo(full);
            if (!top.Exists) throw new FileNotFoundException($"見つかりません: {full}");
            Visit(top, top.Name);
        }
        return files;

        void Visit(FileSystemInfo info, string path)
        {
            cancel.ThrowIfCancellationRequested();
            if (info.LinkTarget != null) { links.Add(info.FullName); return; }     // OneDrive のファイルは、リンクではないので入る
            if (!Names.IsValid(path)) throw new IOException($"Windows で使えない名前なので、入れられません: {path}");
            if (!names.Add(path)) throw new IOException($"同じ名前のものが 2 つあります: {path}");
            if (info is not DirectoryInfo folder)
            {
                files.Add(new(info.FullName, path, Detect(info.FullName), ((FileInfo)info).Length, info.LastWriteTimeUtc.Ticks, AttributesOf(info)));
                return;
            }
            entries.Add(new Entry(path + "/", 0, folder.LastWriteTimeUtc.Ticks, 0, AttributesOf(folder)));
            foreach (var child in folder.EnumerateFileSystemInfos("*", all)) Visit(child, $"{path}/{child.Name}");
        }
    }

    private static EntryAttributes AttributesOf(FileSystemInfo info)
    {
        if (!OperatingSystem.IsWindows()) return 0;
        var a = info.Attributes;
        return ((a & FileAttributes.ReadOnly) != 0 ? EntryAttributes.ReadOnly : 0) | ((a & FileAttributes.Hidden) != 0 ? EntryAttributes.Hidden : 0) | ((a & FileAttributes.System) != 0 ? EntryAttributes.System : 0);
    }

    /// <summary>更新日時と属性を戻す。属性は最後。読取り専用にした後では、日時を変えられない。</summary>
    private static void Restore(FileSystemInfo info, Entry entry)
    {
        if (entry.Modified > 504_911_232_000_000_000 && entry.Modified < DateTime.MaxValue.Ticks) info.LastWriteTimeUtc = new DateTime(entry.Modified, DateTimeKind.Utc);     // 1601 年より前は、Windows で表せない
        if (!OperatingSystem.IsWindows() || entry.Attributes == 0) return;
        info.Attributes |= ((entry.Attributes & EntryAttributes.ReadOnly) != 0 ? FileAttributes.ReadOnly : 0) | ((entry.Attributes & EntryAttributes.Hidden) != 0 ? FileAttributes.Hidden : 0) | ((entry.Attributes & EntryAttributes.System) != 0 ? FileAttributes.System : 0);
    }

    /// <summary>自分で作った作業用のフォルダーを消す。読取り専用のファイルが入っていても消せるようにする。</summary>
    public static void DeleteWork(string folder)
    {
        if (!Directory.Exists(folder)) return;
        if (OperatingSystem.IsWindows())
            foreach (var info in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
                if ((info.Attributes & FileAttributes.ReadOnly) != 0) info.Attributes &= ~FileAttributes.ReadOnly;
        Directory.Delete(folder, recursive: true);
    }

    private static FileStream Open(string file) => new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);

    /// <summary>ファイルを順に読み、種類が変わるか、いっぱいになるたびに区切る。</summary>
    private static IEnumerable<(ContentKind Kind, byte[] Data)> Split(List<Source> order, List<Entry> entries)
    {
        foreach (var group in order.GroupBy(x => x.Kind))
        {
            byte[] block = new byte[BlockBytes];
            int filled = 0;
            foreach (var source in group)
            {
                var crc = new Crc32();
                long size = 0;
                using var input = Open(source.File);
                for (int n; (n = input.Read(block, filled, BlockBytes - filled)) > 0;)
                {
                    crc.Append(block.AsSpan(filled, n));
                    filled += n;
                    size += n;
                    if (filled == BlockBytes) { yield return (group.Key, block); block = new byte[BlockBytes]; filled = 0; }
                }
                entries.Add(new Entry(source.Path, size, source.Modified, crc.GetCurrentHashAsUInt32(), source.Attributes));
            }
            if (filled > 0) yield return (group.Key, block[..filled]);
        }
    }

    private static Method[] Tries(ContentKind kind) => kind switch
    {
        ContentKind.Text => [Method.Text],
        ContentKind.Table => [Method.Table, Method.Text],
        ContentKind.Code => [Method.Code, Method.Binary],
        _ => [Method.Binary],
    };

    /// <summary>種類に合う縮め方のうち、小さくなるものを選ぶ。縮まなければ、そのまま入れる。</summary>
    private static Packed Compress(byte[] data, ContentKind kind, bool ahead, Meter meter)
    {
        var tries = Tries(kind);
        var stored = new Packed(new Block(Method.Stored, data.Length, data.Length), data);
        if (!LooksPackable(data)) { meter.Add((long)data.Length * tries.Length); return stored; }

        // 大きい区切りでは、全部を試すと時間が倍になる。実行ファイルは専用の縮め方がいつも勝つので決めてしまい、表は一部だけで比べる。
        if (tries.Length > 1 && data.Length >= SampleBytes * 4)
        {
            byte[] sample = kind == ContentKind.Code ? [] : Sample(data);
            tries = [kind == ContentKind.Code ? Method.Code : tries.MinBy(m => Encode(sample, m, false, _ => meter.Add(0)).Bytes.Length)];
        }
        int weight = Tries(kind).Length / tries.Length;
        var results = new Packed[tries.Length];
        Meter.Parallel(tries.Length, ahead ? tries.Length : 1, i => results[i] = Encode(data, tries[i], ahead, n => meter.Add((long)n * weight)));
        var best = results.Append(stored).MinBy(p => p.Bytes.Length)!;
        // 元に戻せない書庫を作らないよう、その場で展開して比べる。展開は速いので、かかる時間は少し。
        if (best != stored && !Decode(best.Block, best.Bytes).AsSpan().SequenceEqual(data)) throw new InvalidDataException("圧縮した中身が元に戻りません。");
        return best;
    }

    private const int SampleBytes = 1 << 20;

    /// <summary>離れた 4 か所から、続きを少しずつ集める。</summary>
    private static byte[] Sample(byte[] data)
    {
        const int Piece = SampleBytes / 4;
        var sample = new byte[SampleBytes];
        for (int i = 0; i < 4; i++) data.AsSpan((int)((long)(data.Length - Piece) * (2 * i + 1) / 8), Piece).CopyTo(sample.AsSpan(i * Piece));
        return sample;
    }

    private static Packed Encode(byte[] data, Method method, bool ahead, Action<int> advance)
    {
        byte[] body = method switch
        {
            Method.Table => Filters.SplitColumns(data),
            Method.Code => Filters.SplitCalls(data),
            _ => data,
        };
        var output = new MemoryStream();
        Write(output, body, Model(method, advance, ahead));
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

    /// <summary>縮め方ごとの手がかり。書庫の形式の一部なので、変えずに、新しい縮め方を足す。</summary>
    private static LzContext Model(Method method, Action<int>? advance = null, bool ahead = false) => new(method switch
    {
        Method.Text => new Tuning(PreviousBits: 4, PlaceBits: 0),
        Method.Table => new Tuning(PreviousBits: 8, PlaceBits: 0),
        _ => new Tuning(PreviousBits: 3, PlaceBits: 2),
    }, advance, ahead);

    internal static void Write<T>(Stream output, T value, ContextModel<T> model)
    {
        using var writer = new ContextStreamWriter<T>(output, model);
        writer.WriteBlock([value]);
        writer.Complete();
    }

    internal static T Read<T>(Stream input, ContextModel<T> model)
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
        return Format.ReadHead(input);
    }

    /// <summary>取り出す。<paramref name="only"/> を渡すと、選んだファイルだけを、要る区切りだけ読んで取り出す。</summary>
    public static void Unpack(string archive, string folder, Func<Entry, bool>? only = null, IProgress<ArchiveProgress>? progress = null, CancellationToken cancel = default)
    {
        string root = Path.GetFullPath(folder);
        using var input = File.OpenRead(archive);
        var index = Format.ReadHead(input);
        byte[]? mark = WebMark.Read(archive);

        var wanted = new List<(Entry Entry, string Target, long Start)>();
        long start = 0;
        foreach (var e in index.Entries)
        {
            if (only == null || only(e)) wanted.Add((e, Path.Combine(root, e.Path), start));
            start += e.Size;
        }
        if (only != null && wanted.Count == 0) throw new FileNotFoundException("選んだファイルが、書庫にありません。");
        var meter = new Meter(progress, cancel) { Text = "展開しています" };
        meter.Start(wanted.Sum(w => w.Entry.Size));

        // 要る区切りだけを、同時に展開する。wanted も区切りも前から順なので、1 回なめればよい。
        var blocks = new List<(Block Block, long Start, long Offset)>();
        long at = 0, offset = input.Position;
        int next = 0;
        foreach (var b in index.Blocks)
        {
            long end = at + b.Size;
            while (next < wanted.Count && wanted[next].Start + wanted[next].Entry.Size <= at) next++;
            if (next < wanted.Count && FirstWithContent(next) is { } first && first < end) blocks.Add((b, at, offset));
            at = end;
            offset += b.Packed;
        }

        Directory.CreateDirectory(root);
        using var data = Blocks(input, blocks, cancel).GetEnumerator();
        (long Start, byte[] Data) now = (0, []);
        foreach (var (entry, target, from) in wanted)
        {
            cancel.ThrowIfCancellationRequested();
            if (entry.Path.EndsWith('/')) { Directory.CreateDirectory(target); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            bool complete = false;
            using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1))     // すでにあるファイルは上書きしない
            {
                try
                {
                    var crc = new Crc32();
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
                        meter.Add(piece.Length);
                    }
                    if (crc.GetCurrentHashAsUInt32() != entry.Checksum) throw new InvalidDataException($"検査値が合いません: {entry.Path}");
                    complete = true;
                }
                finally
                {
                    if (!complete) { output.Dispose(); File.Delete(target); }     // 壊れた中身を、正しいファイルのように残さない
                }
            }
            WebMark.Write(target, mark);
            Restore(new FileInfo(target), entry);
        }
        // フォルダーの日時は、中にファイルを作ると変わるので、最後に内側から戻す。
        foreach (var (entry, target, _) in Enumerable.Reverse(wanted)) if (entry.Path.EndsWith('/')) Restore(new DirectoryInfo(target), entry);
        progress?.Report(new(1, "終わりました"));

        long? FirstWithContent(int i)
        {
            for (; i < wanted.Count; i++) if (wanted[i].Entry.Size > 0) return wanted[i].Start;
            return null;
        }
    }

    /// <summary>
    /// 書庫の隣などに、まとめて取り出す。中の一番上が 1 つだけならそれを、いくつもあれば書庫と同じ名前のフォルダーを作る。
    /// 全部そろってから本当の名前にするので、失敗や中止のときは何も残らない。
    /// </summary>
    /// <returns>できたファイルかフォルダー。</returns>
    public static string UnpackInto(string archive, string parent, IProgress<ArchiveProgress>? progress = null, CancellationToken cancel = default)
    {
        string work = Path.Combine(Path.GetFullPath(parent), $".{Guid.NewGuid():N}.work");
        try
        {
            Unpack(archive, work, null, progress, cancel);
            string[] top = Directory.GetFileSystemEntries(work);
            bool one = top.Length == 1;
            string from = one ? top[0] : work;
            bool folder = Directory.Exists(from);
            string name = one ? Path.GetFileName(from) : Path.GetFileNameWithoutExtension(archive);
            string target = Names.Unused(Path.Combine(Path.GetFullPath(parent), name), folder);
            if (folder) Directory.Move(from, target); else File.Move(from, target);
            return target;
        }
        finally { DeleteWork(work); }
    }

    private static IEnumerable<(long Start, byte[] Data)> Blocks(FileStream input, List<(Block Block, long Start, long Offset)> blocks, CancellationToken cancel)
    {
        foreach (var batch in blocks.Chunk(Environment.ProcessorCount))
        {
            cancel.ThrowIfCancellationRequested();
            var read = batch.Select(b =>
            {
                var packed = new byte[b.Block.Packed];
                input.Position = b.Offset;
                input.ReadExactly(packed);
                return (b.Block, b.Start, Packed: packed);
            }).ToArray();
            var result = new (long, byte[])[read.Length];
            Meter.Parallel(read.Length, read.Length, i => result[i] = (read[i].Start, Decode(read[i].Block, read[i].Packed)));
            foreach (var r in result) yield return r;
        }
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
        using var input = Open(file);
        var head = new byte[65536];
        return Detect(head.AsSpan(0, input.ReadAtLeast(head, head.Length, throwOnEndOfStream: false)));
    }

    /// <summary>名前ではなく中身の先頭から、種類を見分ける。</summary>
    internal static ContentKind Detect(ReadOnlySpan<byte> head)
    {
        if (Machine.IsX86(head)) return ContentKind.Code;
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
