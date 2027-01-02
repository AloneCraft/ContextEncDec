namespace ContextEncDec.Archiver;

/// <summary>中身の種類。種類ごとに、並べ替えと手がかりの選び方を変える。</summary>
public enum ContentKind { Text, Table, Binary, Code }

/// <summary>区切りの縮め方。</summary>
public enum Method { Stored, Text, Table, Binary, Code }

/// <summary>書庫の中の 1 ファイルか、空のフォルダー(名前の最後が「/」)。中身は、一覧の順にすべてつなげた列の中にある。</summary>
public sealed record Entry(string Path, long Size, long Modified, uint Checksum);

/// <summary>中身の 1 区切り。ほかの区切りがなくても展開できる。</summary>
public sealed record Block(Method Method, int Size, int Packed);

/// <summary>書庫の先頭に置く一覧。</summary>
public sealed record Index(List<Entry> Entries, List<Block> Blocks);

internal sealed class EntryContext : ContextModel<Entry>
{
    private readonly TextModel _path;
    private readonly IntModel _size, _modified;
    private readonly Kept<long> _last;

    public EntryContext()
    {
        _path = Text(repeats: true);
        _size = Integer();
        _modified = Integer();
        _last = Keep(0L);
    }

    public override Entry Code<TC>(ref TC c, Entry v)
    {
        bool read = TC.IsDecoding;
        string path = _path.Code(ref c, read ? "" : v.Path);
        long size = (long)Within(ref c, _size.Code(ref c, read ? 0 : (ulong)v.Size), long.MaxValue);
        long modified = unchecked(_last.Value + _modified.CodeSigned(ref c, read ? 0 : v.Modified - _last.Value));
        uint checksum = c.Raw(read ? 0 : v.Checksum, 32);
        _last.Value = modified;
        return read ? new Entry(path, size, modified, checksum) : v;
    }
}

internal sealed class BlockContext : ContextModel<Block>
{
    private readonly SymbolModel _method;
    private readonly IntModel _size;

    public BlockContext()
    {
        _method = Symbols(5);
        _size = Integer(contexts: 2);
    }

    public override Block Code<TC>(ref TC c, Block v)
    {
        bool read = TC.IsDecoding;
        int method = _method.Code(ref c, read ? 0 : (int)v.Method);
        int size = (int)Within(ref c, _size.Code(ref c, read ? 0 : (ulong)v.Size, 0), (ulong)Archive.BlockBytes);
        int packed = (int)Within(ref c, _size.Code(ref c, read ? 0 : (ulong)v.Packed, 1), (ulong)Archive.BlockBytes);
        return read ? new Block((Method)method, size, packed) : v;
    }
}

internal sealed class IndexContext : ContextModel<Index>
{
    private readonly ListContext<Entry> _entries;
    private readonly ListContext<Block> _blocks;

    /// <summary>ファイルが多い書庫の一覧も読めるようにする。</summary>
    public override ContextLimits Limits => new(2L << 30, 0);

    public IndexContext()
    {
        _entries = Child(new ListContext<Entry>(new EntryContext()));
        _blocks = Child(new ListContext<Block>(new BlockContext()));
    }

    public override Index Code<TC>(ref TC c, Index v)
    {
        bool read = TC.IsDecoding;
        var entries = _entries.Code(ref c, read ? [] : v.Entries);
        var blocks = _blocks.Code(ref c, read ? [] : v.Blocks);
        return read ? new Index(entries, blocks) : v;
    }
}
