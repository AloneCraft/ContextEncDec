using System.Text;

namespace ContextEncDec.Archiver.Tests;

public sealed class ArchiveTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("ced-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string At(params string[] parts) => Path.Combine([_root, .. parts]);

    private void Put(string path, byte[] data)
    {
        string full = At(path.Split('/'));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, data);
    }

    private void MakeSample()
    {
        var random = new Random(1);
        var noise = new byte[300_000];
        random.NextBytes(noise);
        Put("元/写真.jpg", noise);
        Put("元/説明.txt", Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(0, 3000).Select(i => $"{i} 行目です。同じ言葉がよく出ます。\r\n"))));
        Put("元/表/売上.csv", Encoding.UTF8.GetBytes("日付,店,数\n" + string.Concat(Enumerable.Range(0, 5000).Select(i => $"2027-01-{i % 28 + 1:00},{i % 7},{random.Next(100)}\n"))));
        Put("元/プログラム.dll", File.ReadAllBytes(typeof(Archive).Assembly.Location));
        Put("元/空.txt", []);
        Put("元/1.bin", [0]);
        Directory.CreateDirectory(At("元", "空のフォルダー"));
        File.SetLastWriteTimeUtc(At("元", "説明.txt"), new DateTime(2020, 2, 3, 4, 5, 6, DateTimeKind.Utc));
    }

    private static Dictionary<string, string> Read(string folder) => new DirectoryInfo(folder).EnumerateFileSystemInfos("*", SearchOption.AllDirectories)
        .ToDictionary(f => Path.GetRelativePath(folder, f.FullName), f => f is FileInfo ? Convert.ToBase64String(File.ReadAllBytes(f.FullName)) : "フォルダー");

    [Fact]
    public void 元に戻る()
    {
        MakeSample();
        Assert.Empty(Archive.Pack(At("a.ced"), [At("元")]));
        string result = Archive.UnpackInto(At("a.ced"), At());
        Assert.Equal(At("元 (2)"), result);               // 中の一番上が 1 つなら、二重のフォルダーにしない
        Assert.Equal(Read(At("元")), Read(result));
        Assert.Equal(new DateTime(2020, 2, 3, 4, 5, 6, DateTimeKind.Utc), File.GetLastWriteTimeUtc(Path.Combine(result, "説明.txt")));
        Assert.Equal(["a.ced", "元", "元 (2)"], Directory.GetFileSystemEntries(At()).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void いくつか選ぶと書庫の名前のフォルダーに入る()
    {
        MakeSample();
        Archive.Pack(At("a.ced"), [At("元", "説明.txt"), At("元", "表")]);
        string result = Archive.UnpackInto(At("a.ced"), At());
        Assert.Equal(At("a"), result);
        Assert.Equal(new HashSet<string> { "表", Path.Combine("表", "売上.csv"), "説明.txt" }, Read(result).Keys.ToHashSet());
    }

    [Fact]
    public void 選んだものだけ取り出す()
    {
        MakeSample();
        Archive.Pack(At("a.ced"), [At("元")]);
        foreach (string one in Archive.List(At("a.ced")).Entries.Select(e => e.Path).Where(p => !p.EndsWith('/')))
        {
            string to = At("出力", Guid.NewGuid().ToString());
            Archive.Unpack(At("a.ced"), to, e => e.Path == one);
            Assert.Equal(File.ReadAllBytes(At(one.Split('/'))), File.ReadAllBytes(Path.Combine(to, one)));
            Assert.Single(Directory.GetFiles(to, "*", SearchOption.AllDirectories));
        }
        Archive.Unpack(At("a.ced"), At("空"), e => FolderView.Contains(["元/表/", "元/空のフォルダー/"], e.Path));
        Assert.Equal(4, Read(At("空")).Count);
    }

    [Fact]
    public void 区切りをまたぐ大きいファイル()
    {
        var data = new byte[Archive.BlockBytes * 2 + 12345];
        for (int i = 0; i < data.Length; i++) data[i] = (byte)(i / 1000);
        Put("大.bin", data);
        Put("小.bin", [0, 1, 2]);
        Archive.Pack(At("a.ced"), [At("大.bin"), At("小.bin")]);
        Assert.Equal(3, Archive.List(At("a.ced")).Blocks.Count);
        Archive.Unpack(At("a.ced"), At("o"), e => e.Path == "小.bin");
        Assert.Equal([0, 1, 2], File.ReadAllBytes(At("o", "小.bin")));
        Archive.Unpack(At("a.ced"), At("p"));
        Assert.True(data.AsSpan().SequenceEqual(File.ReadAllBytes(At("p", "大.bin"))));
    }

    [Fact]
    public void 中止すると何も残らない()
    {
        MakeSample();
        using (var stop = new CancellationTokenSource())
        {
            var now = new Now(p => { if (p.Text == "圧縮しています") stop.Cancel(); });
            Assert.ThrowsAny<OperationCanceledException>(() => Archive.Pack(At("a.ced"), [At("元")], now, stop.Token));
        }
        Assert.Equal(["元"], Directory.GetFileSystemEntries(At()).Select(Path.GetFileName));

        Archive.Pack(At("a.ced"), [At("元")]);
        using (var stop = new CancellationTokenSource())
        {
            var now = new Now(p => { if (p.Text == "展開しています") stop.Cancel(); });
            Assert.ThrowsAny<OperationCanceledException>(() => Archive.UnpackInto(At("a.ced"), At(), now, stop.Token));
        }
        Assert.Equal(2, Directory.GetFileSystemEntries(At()).Length);
    }

    private sealed class Now(Action<ArchiveProgress> tell) : IProgress<ArchiveProgress> { public void Report(ArchiveProgress value) => tell(value); }

    [Fact]
    public void 進み具合は増えて終わる()
    {
        MakeSample();
        var seen = new List<double>();
        Archive.Pack(At("a.ced"), [At("元")], new Now(p => { lock (seen) seen.Add(p.Ratio); }));
        Assert.All(seen, r => Assert.InRange(r, 0, 1));
        Assert.Equal(1, seen[^1]);
    }

    [Fact]
    public void 壊れた書庫は例外になり何も残らない()
    {
        MakeSample();
        Archive.Pack(At("a.ced"), [At("元")]);
        byte[] good = File.ReadAllBytes(At("a.ced"));
        Directory.Delete(At("元"), true);
        var random = new Random(5);
        for (int i = 0; i < 150; i++)
        {
            byte[] bad = (byte[])good.Clone();
            if (i % 3 == 0) bad = bad[..random.Next(bad.Length)];
            else bad[random.Next(i % 3 == 1 ? 600 : bad.Length)] ^= (byte)(1 << random.Next(8));
            File.WriteAllBytes(At("a.ced"), bad);
            Assert.ThrowsAny<Exception>(() => Archive.UnpackInto(At("a.ced"), At()));
            Assert.Single(Directory.GetFileSystemEntries(At()));
        }
    }

    [Theory]
    [InlineData("../外.txt"), InlineData("a/../../外.txt"), InlineData("/外.txt"), InlineData("C:/外.txt"), InlineData("a\\..\\外.txt"), InlineData("a.txt:stream")]
    [InlineData("NUL"), InlineData("a/con.txt"), InlineData("COM1"), InlineData("LPT¹.txt"), InlineData("末尾."), InlineData("末尾 "), InlineData(""), InlineData("/"), InlineData("a//b"), InlineData("a\nb"), InlineData("a?")]
    public void 危ない名前は取り出さない(string name)
    {
        Assert.False(Names.IsValid(name));
        using (var file = File.Create(At("a.ced"))) Format.WriteHead(file, new Index([new("先.txt", 0, 0, 0), new(name, 0, 0, 0)], []));
        Assert.Throws<InvalidDataException>(() => Archive.Unpack(At("a.ced"), At("o")));
        Assert.False(Directory.Exists(At("o")));
    }

    [Theory]
    [InlineData("a.txt"), InlineData("日本語/あ い.txt"), InlineData(".gitignore"), InlineData("console.log"), InlineData("空/"), InlineData("COM10")]
    public void 普通の名前は使える(string name) => Assert.True(Names.IsValid(name));

    [Fact]
    public void 大文字と小文字だけ違う名前は重なるとみなす()
    {
        using (var file = File.Create(At("a.ced"))) Format.WriteHead(file, new Index([new("a.txt", 0, 0, 0), new("A.TXT", 0, 0, 0)], []));
        Assert.Throws<InvalidDataException>(() => Archive.List(At("a.ced")));
    }

    [Fact]
    public void すでにあるものは上書きしない()
    {
        Put("a.txt", [1]);
        Put("b.ced", [2]);
        Assert.Throws<IOException>(() => Archive.Pack(At("b.ced"), [At("a.txt")]));
        Archive.Pack(At("c.ced"), [At("a.txt")]);
        Assert.Throws<IOException>(() => Archive.Unpack(At("c.ced"), At()));
        Assert.Equal([1], File.ReadAllBytes(At("a.txt")));
        Assert.Equal(At("a (2).txt"), Archive.UnpackInto(At("c.ced"), At()));
    }

    [Fact]
    public void 書庫の名前()
    {
        Put("箱/a.b.txt", []);
        Directory.CreateDirectory(At("箱", "v1.2"));
        Assert.Equal(At("箱", "a.b.ced"), Names.ForArchive([At("箱", "a.b.txt")]));
        Assert.Equal(At("箱", "v1.2.ced"), Names.ForArchive([At("箱", "v1.2")]));
        Assert.Equal(At("箱", "箱.ced"), Names.ForArchive([At("箱", "a.b.txt"), At("箱", "v1.2")]));
        Put("箱/箱.ced", []);
        Assert.Equal(At("箱", "箱 (2).ced"), Names.ForArchive([At("箱", "a.b.txt"), At("箱", "v1.2")]));
    }

    [Fact]
    public void フォルダーごとに見せる()
    {
        Entry[] entries = [new("a/b/1.txt", 10, 5, 0), new("a/2.txt", 20, 9, 0), new("3.txt", 1, 1, 0), new("空/", 0, 7, 0)];
        Assert.Equal([new("a", "a/", true, 30, 9), new("空", "空/", true, 0, 7), new("3.txt", "3.txt", false, 1, 1)], FolderView.Items(entries, ""));
        Assert.Equal([new("b", "a/b/", true, 10, 5), new("2.txt", "a/2.txt", false, 20, 9)], FolderView.Items(entries, "a/"));
        Assert.Empty(FolderView.Items(entries, "空/"));
        Assert.Equal("a/", FolderView.Parent("a/b/"));
        Assert.Equal("", FolderView.Parent("a/"));
    }

    [Fact]
    public void ファイルが多くても一覧を読める()
    {
        var entries = Enumerable.Range(0, 200_000).Select(i => new Entry($"フォルダー{i / 100}/ファイル {i}.txt", 0, i, (uint)i * 2654435761)).ToList();
        using (var file = File.Create(At("a.ced"))) Format.WriteHead(file, new Index(entries, []));
        Assert.Equal(entries, Archive.List(At("a.ced")).Entries);
    }

    [Fact]
    public void リンクはたどらない()
    {
        Put("元/a.txt", [1]);
        try { Directory.CreateSymbolicLink(At("元", "輪"), At("元")); }
        catch (IOException) { return; }                   // Windows で、リンクを作る権限がないとき
        catch (UnauthorizedAccessException) { return; }
        Assert.Equal([At("元", "輪")], Archive.Pack(At("a.ced"), [At("元")]));
        Assert.Equal(["元/", "元/a.txt"], Archive.List(At("a.ced")).Entries.Select(e => e.Path));
    }

    [Fact]
    public void インターネットの印を引き継ぐ()
    {
        if (!OperatingSystem.IsWindows()) return;
        Put("a.txt", [1]);
        Archive.Pack(At("a.ced"), [At("a.txt")]);
        File.WriteAllText(At("a.ced") + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n");
        string result = Archive.UnpackInto(At("a.ced"), At());
        Assert.Contains("ZoneId=3", File.ReadAllText(result + ":Zone.Identifier"));
    }
}

public class FilterTests
{
    [Fact]
    public void 並べ替えは必ず元に戻る()
    {
        var random = new Random(7);
        byte[] common = [0xE8, 0xE9, 0x0F, 0x84, 0x48, 0x8D, 0x05, (byte)',', (byte)'\n', (byte)'\t', 0, 255];
        for (int i = 0; i < 20_000; i++)
        {
            var data = new byte[random.Next(60)];
            for (int k = 0; k < data.Length; k++) data[k] = random.Next(3) == 0 ? (byte)random.Next(256) : common[random.Next(common.Length)];
            Assert.Equal(data, Filters.JoinCalls(Filters.SplitCalls(data)));
            Assert.Equal(data, Filters.JoinColumns(Filters.SplitColumns(data)));
        }
    }

    [Fact]
    public void 先回りして探しても同じ結果になる()
    {
        var random = new Random(3);
        var data = new byte[200_000];
        for (int i = 0; i < data.Length; i++) data[i] = i > 5000 && random.Next(40) > 0 ? data[i - 1 - random.Next(3) * 700] : (byte)random.Next(20);
        foreach (int size in new[] { 0, 1, 5, 8192, 8193, data.Length })
        {
            byte[] one = ContextCoder.Encode(data[..size], new LzContext(new(3, 2))), two = ContextCoder.Encode(data[..size], new LzContext(new(3, 2), null, ahead: true));
            Assert.Equal(one, two);
            Assert.Equal(data[..size], ContextCoder.Decode(two, new LzContext(new(3, 2))));
        }
        // 途中でやめても、探すスレッドを待って止まらない。
        Assert.Throws<OperationCanceledException>(() => ContextCoder.Encode(data, new LzContext(new(3, 2), _ => throw new OperationCanceledException(), ahead: true)));
    }

    [Fact]
    public void 実行ファイルの種類を見分ける()
    {
        byte[] own = File.ReadAllBytes(typeof(Archive).Assembly.Location);                 // 中間言語だけ
        Assert.Equal(ContentKind.Binary, Archive.Detect(own.AsSpan(0, Math.Min(own.Length, 65536))));
        if (System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.X64)
        {
            foreach (string path in new[] { typeof(object).Assembly.Location, Environment.ProcessPath! })
            {
                byte[] file = File.ReadAllBytes(path);
                Assert.Equal(ContentKind.Code, Archive.Detect(file.AsSpan(0, Math.Min(file.Length, 65536))));
            }
        }
        // どこで切れていても、壊れていても、例外にはならない。
        var random = new Random(9);
        for (int i = 0; i < 3000; i++)
        {
            byte[] bad = own[..random.Next(1024)];
            for (int k = 0; k < 3 && bad.Length > 2; k++) bad[random.Next(2, bad.Length)] = (byte)random.Next(256);
            Machine.IsX86(bad);
        }
    }
}
