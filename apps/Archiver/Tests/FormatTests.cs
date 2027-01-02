using System.Buffers.Binary;
using System.IO.Hashing;
using System.Security.Cryptography;

namespace ContextEncDec.Archiver.Tests;

/// <summary>
/// 前の版が作った書庫を、ずっと読めることを守る。Formats の書庫は作り直さない。
/// ここが失敗したら、直すのは見本ではなくプログラムの側である。
/// </summary>
public sealed class FormatTests : IDisposable
{
    private static readonly string s_samples = Path.Combine(AppContext.BaseDirectory, "Formats");

    private readonly string _root = Directory.CreateTempSubdirectory("ced-").FullName;

    public void Dispose() => Archive.DeleteWork(_root);

    private string At(string name) => Path.Combine(_root, name);

    private static IEnumerable<string[]> Expected(string top) => File.ReadAllLines(Path.Combine(s_samples, "中身.tsv")).Select(l => l.Split('\t')).Where(l => l[0].StartsWith(top));

    [Theory]
    [InlineData(0, "混合", "混ざったもの"), InlineData(0, "そのまま", "縮まない.bin")]
    [InlineData(1, "混合", "混ざったもの"), InlineData(1, "そのまま", "縮まない.bin")]
    public void 前の版の書庫を取り出せる(int version, string name, string top)
    {
        string archive = Path.Combine(s_samples, $"{version}-{name}.ced");
        string made = Archive.UnpackInto(archive, _root);
        Assert.Equal(At(top), made);
        int files = 0;
        foreach (string[] line in Expected(top))
        {
            long modified = long.Parse(line[2]);
            if (version == 0) modified -= modified % 10_000_000;      // 0.1 は秒までしか残さない
            if (line[0].EndsWith('/'))
            {
                Assert.True(Directory.Exists(At(line[0])));
                if (version > 0) Assert.Equal(modified, Directory.GetLastWriteTimeUtc(At(line[0])).Ticks);
                continue;
            }
            files++;
            byte[] data = File.ReadAllBytes(At(line[0]));
            Assert.Equal(line[1], data.Length.ToString());
            Assert.Equal(line[3], Convert.ToHexStringLower(SHA256.HashData(data)));
            Assert.Equal(modified, File.GetLastWriteTimeUtc(At(line[0])).Ticks);
        }
        Assert.Equal(files, Directory.GetFiles(_root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }).Length);
    }

    [Theory]
    [InlineData(0), InlineData(1)]
    public void 見本はすべての縮め方を含む(int version)
    {
        var methods = new[] { "混合", "そのまま" }.SelectMany(n => Archive.List(Path.Combine(s_samples, $"{version}-{n}.ced")).Blocks).Select(b => b.Method);
        Assert.Equal(Enum.GetValues<Method>(), methods.Order());
    }

    [Fact]
    public void 属性が戻る()
    {
        string archive = Path.Combine(s_samples, "1-混合.ced");
        var entries = Archive.List(archive).Entries.ToDictionary(e => Path.GetFileName(e.Path.TrimEnd('/')), e => e.Attributes);
        Assert.Equal(EntryAttributes.ReadOnly, entries["売上.csv"]);
        Assert.Equal(EntryAttributes.Hidden | EntryAttributes.System, entries["空.txt"]);
        Assert.Equal(EntryAttributes.Hidden, entries["空のフォルダー"]);
        Assert.Equal((EntryAttributes)0, entries["説明.txt"]);
        if (!OperatingSystem.IsWindows()) return;

        string made = Archive.UnpackInto(archive, _root);
        Assert.True(File.GetAttributes(Path.Combine(made, "売上.csv")).HasFlag(FileAttributes.ReadOnly));
        Assert.True(File.GetAttributes(Path.Combine(made, "コード", "空.txt")).HasFlag(FileAttributes.Hidden | FileAttributes.System));
        // もう一度入れても、同じ属性になる。
        Archive.Pack(At("b.ced"), [made]);
        Assert.Equal(entries, Archive.List(At("b.ced")).Entries.ToDictionary(e => Path.GetFileName(e.Path.TrimEnd('/')), e => e.Attributes));
    }

    private byte[] Made(List<Extra>? all = null, List<Extra>? each = null)
    {
        var file = new MemoryStream();
        Format.WriteHead(file, new Index([new("a.txt", 3, 1, Crc32.HashToUInt32("abc"u8), EntryAttributes.Hidden), new("b.txt", 0, 2, 0)], [new(Method.Stored, 3, 3)]), new IndexContext(all, each));
        file.Write("abc"u8);
        return file.ToArray();
    }

    private string Failure(byte[] archive)
    {
        File.WriteAllBytes(At("a.ced"), archive);
        return Assert.Throws<InvalidDataException>(() => Archive.List(At("a.ced"))).Message;
    }

    [Fact]
    public void 知らない情報は偶数なら読み飛ばし奇数なら開かない()
    {
        File.WriteAllBytes(At("a.ced"), Made([new(2, [1, 2, 3]), new(1000, [])], [new(4, new byte[5000])]));
        Archive.Unpack(At("a.ced"), At("o"));
        Assert.Equal("abc", File.ReadAllText(Path.Combine(At("o"), "a.txt")));
        Assert.Contains("新しい版", Failure(Made([new(3, [])])));
        Assert.Contains("新しい版", Failure(Made(null, [new(2, []), new(5, [1])])));
    }

    [Fact]
    public void 新しい版の書庫はそう伝える()
    {
        foreach (int at in new[] { 8, 10 })                            // 版と、必要な機能
        {
            byte[] archive = Made();
            BinaryPrimitives.WriteUInt16LittleEndian(archive.AsSpan(at), 2);
            BinaryPrimitives.WriteUInt32LittleEndian(archive.AsSpan(24), Crc32.HashToUInt32(archive.AsSpan(0, 24)));
            Assert.Contains("新しい版", Failure(archive));
        }
        var file = new MemoryStream();
        Format.WriteHead(file, new Index([new("a.txt", 3, 1, 0)], [new((Method)9, 3, 3)]));
        file.Write("abc"u8);
        Assert.Contains("新しい版", Failure(file.ToArray()));
    }

    [Fact]
    public void 壊れ方に合った知らせを出す()
    {
        byte[] good = Made();
        Assert.Contains("途中で切れています", Failure(good[..^1]));
        Assert.Contains("途中で切れています", Failure(good[..20]));
        Assert.Contains("余分", Failure([.. good, 0]));
        Assert.Contains("書庫ではありません", Failure([]));
        Assert.Contains("書庫ではありません", Failure("PK\x03\x04これは ZIP です"u8.ToArray()));
        for (int i = 8; i < Format.HeadBytes; i++)
        {
            byte[] bad = [.. good];
            bad[i] ^= 1;
            Assert.Contains("先頭が壊れています", Failure(bad));       // 版の番号が壊れても「新しい版」とは言わない
        }
    }

    [Fact]
    public void 更新日時は細かいところまで戻る()
    {
        File.WriteAllText(At("a.txt"), "x");
        var time = new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc).AddTicks(1_234_500);
        File.SetLastWriteTimeUtc(At("a.txt"), time);
        Archive.Pack(At("a.ced"), [At("a.txt")]);
        Assert.Equal(time, File.GetLastWriteTimeUtc(Archive.UnpackInto(At("a.ced"), _root)));
    }
}
