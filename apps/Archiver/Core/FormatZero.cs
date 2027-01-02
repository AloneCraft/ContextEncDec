namespace ContextEncDec.Archiver;

// 0.1 が書いた書庫の一覧。読むためだけに残す。変えると、0.1 の書庫が開けなくなる。

internal sealed class EntryContextZero : ContextModel<Entry>
{
    private readonly TextModel _path;
    private readonly IntModel _size, _modified;
    private readonly Kept<long> _last;

    public EntryContextZero()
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
        long modified = unchecked(_last.Value + _modified.CodeSigned(ref c, read ? 0 : v.Modified / 10_000_000 - _last.Value));
        uint checksum = c.Raw(read ? 0 : v.Checksum, 32);
        _last.Value = modified;
        return read ? new Entry(path, size, unchecked(modified * 10_000_000), checksum) : v;
    }
}

internal sealed class BlockContextZero : ContextModel<Block>
{
    private readonly SymbolModel _method;
    private readonly IntModel _size;

    public BlockContextZero()
    {
        _method = Symbols(5);
        _size = Integer(contexts: 2);
    }

    public override Block Code<TC>(ref TC c, Block v)
    {
        bool read = TC.IsDecoding;
        int method = _method.Code(ref c, read ? 0 : (int)v.Method);
        int size = (int)Within(ref c, _size.Code(ref c, read ? 0 : (ulong)v.Size, 0), (ulong)16 << 20);
        int packed = (int)Within(ref c, _size.Code(ref c, read ? 0 : (ulong)v.Packed, 1), (ulong)16 << 20);
        return read ? new Block((Method)method, size, packed) : v;
    }
}

internal sealed class IndexContextZero : ContextModel<Index>
{
    private readonly ListContext<Entry> _entries;
    private readonly ListContext<Block> _blocks;

    /// <summary>ファイルが多い書庫の一覧も読めるようにする。</summary>
    public override ContextLimits Limits => new(2L << 30, 0);

    public IndexContextZero()
    {
        _entries = Child(new ListContext<Entry>(new EntryContextZero()));
        _blocks = Child(new ListContext<Block>(new BlockContextZero()));
    }

    public override Index Code<TC>(ref TC c, Index v)
    {
        bool read = TC.IsDecoding;
        var entries = _entries.Code(ref c, read ? [] : v.Entries);
        var blocks = _blocks.Code(ref c, read ? [] : v.Blocks);
        return read ? new Index(entries, blocks) : v;
    }
}
