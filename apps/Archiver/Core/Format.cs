using System.Buffers.Binary;
using System.IO.Hashing;

namespace ContextEncDec.Archiver;

/// <summary>中身の種類。種類ごとに、並べ替えと手がかりの選び方を変える。書庫には入らない。</summary>
public enum ContentKind { Text, Table, Binary, Code }

/// <summary>区切りの縮め方。番号は書庫に入るので、変えない。新しい縮め方は後ろに足す(15 まで)。</summary>
public enum Method { Stored = 0, Text = 1, Table = 2, Binary = 3, Code = 4 }

/// <summary>Windows の属性のうち、書庫に入れるもの。値は書庫に入るので、変えない。</summary>
[Flags]
public enum EntryAttributes { ReadOnly = 1, Hidden = 2, System = 4 }

/// <summary>書庫の中の 1 ファイルか、フォルダー(名前の最後が「/」)。中身は、一覧の順にすべてつなげた列の中にある。</summary>
/// <param name="Path">名前。区切りは「/」。</param>
/// <param name="Size">大きさ(バイト)。</param>
/// <param name="Modified">更新日時(UTC)。<see cref="DateTime.Ticks"/> と同じ、100 ナノ秒単位。</param>
/// <param name="Checksum">中身の CRC-32。</param>
/// <param name="Attributes">属性。</param>
public sealed record Entry(string Path, long Size, long Modified, uint Checksum, EntryAttributes Attributes = 0);

/// <summary>中身の 1 区切り。ほかの区切りがなくても展開できる。</summary>
public sealed record Block(Method Method, int Size, int Packed);

/// <summary>書庫の先頭に置く一覧。</summary>
public sealed record Index(List<Entry> Entries, List<Block> Blocks);

/// <summary>後の版が足すかもしれない情報。番号が偶数なら、知らなければ読み飛ばす。奇数なら、知らなければ開かない。</summary>
internal sealed record Extra(int Id, byte[] Data);

/// <summary>書庫の見出しと一覧。決まりは FORMAT.md にある。</summary>
internal static class Format
{
    public const int HeadBytes = 28, Version = 1;

    /// <summary>読む側が受け付ける、区切りの大きさの上限。今書くのは 16 MiB だが、後の版で大きくできるようにする。</summary>
    public const int MaxBlockBytes = (64 << 20) - 1024;

    // 先頭の 1 バイトと改行は、文字として送られて壊れた書庫を見つけるため(PNG と同じ工夫)。
    private static ReadOnlySpan<byte> Magic => [0x89, (byte)'C', (byte)'E', (byte)'D', 0x0D, 0x0A, 0x1A, 0x0A];

    private const string NeedsNewer = "新しい版の Context Archiver で作られた書庫です。Context Archiver を新しくしてください。";

    /// <summary>見出しと一覧を書く。区切りは、この後にそのまま並べる。</summary>
    public static void WriteHead(Stream output, Index index, IndexContext? context = null)
    {
        var list = new MemoryStream();
        Archive.Write(list, index, context ?? new IndexContext());
        Span<byte> head = stackalloc byte[HeadBytes];
        Magic.CopyTo(head);
        BinaryPrimitives.WriteUInt16LittleEndian(head[8..], Version);
        BinaryPrimitives.WriteUInt16LittleEndian(head[10..], 0);                       // 必要な機能。今はない
        BinaryPrimitives.WriteUInt32LittleEndian(head[12..], (uint)list.Length);
        BinaryPrimitives.WriteUInt64LittleEndian(head[16..], (ulong)(HeadBytes + list.Length + index.Blocks.Sum(b => (long)b.Packed)));
        BinaryPrimitives.WriteUInt32LittleEndian(head[24..], Crc32.HashToUInt32(head[..24]));
        output.Write(head);
        list.WriteTo(output);
    }

    /// <summary>見出しと一覧を読み、名前と大きさをすべて確かめる。1 つでもおかしければ、何も取り出さずにやめる。終わると、最初の区切りの前にいる。</summary>
    public static Index ReadHead(Stream input)
    {
        Span<byte> head = stackalloc byte[HeadBytes];
        int got = input.ReadAtLeast(head, HeadBytes, throwOnEndOfStream: false);
        Index index;
        if (head[..Math.Min(got, 4)].SequenceEqual("CXD1"u8))
        {
            input.Position = 0;                          // 0.1 の書庫。見出しがなく、一覧から始まる
            index = Archive.Read(input, new IndexContextZero());
        }
        else
        {
            if (got < 8 || !head[..8].SequenceEqual(Magic)) throw new InvalidDataException("Context Archiver の書庫ではありません。");
            if (got < HeadBytes) throw new InvalidDataException("書庫が途中で切れています。");
            // 見出しの大きさと検査値の場所は、どの版でも同じ。壊れた番号を「新しい版」と間違えないよう、先に検査する。
            if (BinaryPrimitives.ReadUInt32LittleEndian(head[24..]) != Crc32.HashToUInt32(head[..24])) throw new InvalidDataException("書庫の先頭が壊れています。");
            int version = BinaryPrimitives.ReadUInt16LittleEndian(head[8..]);
            if (version == 0) throw new InvalidDataException("書庫の先頭が正しくありません。");
            if (version > Version || BinaryPrimitives.ReadUInt16LittleEndian(head[10..]) != 0) throw new InvalidDataException(NeedsNewer);
            ulong total = BinaryPrimitives.ReadUInt64LittleEndian(head[16..]);
            if (total > (ulong)input.Length) throw new InvalidDataException("書庫が途中で切れています。");
            if (total < (ulong)input.Length) throw new InvalidDataException("書庫の後ろに、余分なデータがあります。");
            index = Archive.Read(input, new IndexContext());
            if (input.Position != HeadBytes + (long)BinaryPrimitives.ReadUInt32LittleEndian(head[12..])) throw new InvalidDataException("一覧の大きさが合いません。");
        }
        Check(index, input.Length - input.Position);
        return index;
    }

    private static void Check(Index index, long rest)
    {
        Int128 files = 0, blocks = 0, packed = 0;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in index.Entries)
        {
            if (!Names.IsValid(e.Path) || e.Path.EndsWith('/') && e.Size != 0) throw new InvalidDataException($"使えない名前です: {e.Path}");
            if (!names.Add(e.Path.TrimEnd('/'))) throw new InvalidDataException($"同じ名前のファイルが 2 つあります: {e.Path}");
            files += e.Size;
        }
        foreach (var b in index.Blocks)
        {
            if (!Enum.IsDefined(b.Method)) throw new InvalidDataException(NeedsNewer);
            if (b.Size == 0) throw new InvalidDataException("空の区切りがあります。");
            blocks += b.Size;
            packed += b.Packed;
        }
        if (files != blocks || packed != rest) throw new InvalidDataException("一覧と中身の大きさが合いません。");
    }

    public static void CheckExtra(int id) { if ((id & 1) != 0) throw new InvalidDataException(NeedsNewer); }
}

// ここから下は、第 1 版の一覧の書き方そのもの。表の数や書く順番を変えると、前の書庫が開けなくなる。

internal sealed class ExtraContext : ContextModel<Extra>
{
    private const int MaxBytes = 1 << 20;

    private readonly IntModel _id, _length;
    private readonly SymbolModel _byte;

    public ExtraContext()
    {
        _id = Integer();
        _length = Integer();
        _byte = Symbols(256);
    }

    public override Extra Code<TC>(ref TC c, Extra v)
    {
        bool read = TC.IsDecoding;
        int id = (int)Within(ref c, _id.Code(ref c, read ? 0 : (ulong)v.Id), int.MaxValue);
        int length = (int)Within(ref c, _length.Code(ref c, read ? 0 : (ulong)v.Data.Length), MaxBytes);
        c.ReserveBytes(length);
        byte[] data = read ? new byte[length] : v.Data;
        for (int i = 0; i < length; i++)
        {
            int b = _byte.Code(ref c, data[i]);
            if (read) data[i] = (byte)b;
        }
        if (read) Format.CheckExtra(id);
        return read ? new Extra(id, data) : v;
    }
}

internal sealed class EntryContext : ContextModel<Entry>
{
    private const long Second = 10_000_000;

    private readonly TextModel _path;
    private readonly IntModel _size, _seconds, _fraction;
    private readonly SymbolModel _attributes;
    private readonly FlagModel _whole;
    private readonly ListContext<Extra> _extras;
    private readonly Kept<long> _last;
    private readonly Kept<int> _lastAttributes;
    private readonly List<Extra> _sample;

    /// <param name="sample">試験で、後の版が足した情報のまねをするときに渡す。</param>
    public EntryContext(List<Extra>? sample = null)
    {
        _path = Text(repeats: true);
        _size = Integer();
        _seconds = Integer();
        _fraction = Integer();
        _attributes = Symbols(16, contexts: 16);
        _whole = Flag();
        _extras = Child(new ListContext<Extra>(new ExtraContext()));
        _last = Keep(0L);
        _lastAttributes = Keep(0);
        _sample = sample ?? [];
    }

    public override Entry Code<TC>(ref TC c, Entry v)
    {
        bool read = TC.IsDecoding;
        string path = _path.Code(ref c, read ? "" : v.Path);
        long size = (long)Within(ref c, _size.Code(ref c, read ? 0 : (ulong)v.Size), long.MaxValue);
        long seconds = unchecked(_last.Value + _seconds.CodeSigned(ref c, read ? 0 : v.Modified / Second - _last.Value));
        int fraction = (int)(read ? 0 : v.Modified % Second);
        if (!_whole.Code(ref c, fraction == 0)) fraction = (int)Within(ref c, _fraction.Code(ref c, (ulong)fraction), Second - 1);
        int attributes = _attributes.Code(ref c, read ? 0 : (int)v.Attributes, _lastAttributes.Value);
        uint checksum = c.Raw(read ? 0 : v.Checksum, 32);
        _extras.Code(ref c, read ? [] : _sample);
        (_last.Value, _lastAttributes.Value) = (seconds, attributes);
        if (!read) return v;
        if (seconds < 0 || seconds > DateTime.MaxValue.Ticks / Second) throw new InvalidDataException("更新日時が範囲外です。");
        return new Entry(path, size, seconds * Second + fraction, checksum, (EntryAttributes)attributes);
    }
}

internal sealed class BlockContext : ContextModel<Block>
{
    private readonly SymbolModel _method;
    private readonly IntModel _size;

    public BlockContext()
    {
        _method = Symbols(16);
        _size = Integer(contexts: 2);
    }

    public override Block Code<TC>(ref TC c, Block v)
    {
        bool read = TC.IsDecoding;
        int method = _method.Code(ref c, read ? 0 : (int)v.Method);
        int size = (int)Within(ref c, _size.Code(ref c, read ? 0 : (ulong)v.Size, 0), Format.MaxBlockBytes);
        int packed = (int)Within(ref c, _size.Code(ref c, read ? 0 : (ulong)v.Packed, 1), Format.MaxBlockBytes);
        return read ? new Block((Method)method, size, packed) : v;
    }
}

internal sealed class IndexContext : ContextModel<Index>
{
    private readonly ListContext<Extra> _extras;
    private readonly ListContext<Entry> _entries;
    private readonly ListContext<Block> _blocks;
    private readonly List<Extra> _sample;

    public IndexContext(List<Extra>? sample = null, List<Extra>? entrySample = null)
    {
        _extras = Child(new ListContext<Extra>(new ExtraContext()));
        _entries = Child(new ListContext<Entry>(new EntryContext(entrySample)));
        _blocks = Child(new ListContext<Block>(new BlockContext()));
        _sample = sample ?? [];
    }

    /// <summary>ファイルが多い書庫の一覧も読めるようにする。</summary>
    public override ContextLimits Limits => new(2L << 30, 0);

    public override Index Code<TC>(ref TC c, Index v)
    {
        bool read = TC.IsDecoding;
        _extras.Code(ref c, read ? [] : _sample);
        var entries = _entries.Code(ref c, read ? [] : v.Entries);
        var blocks = _blocks.Code(ref c, read ? [] : v.Blocks);
        return read ? new Index(entries, blocks) : v;
    }
}
