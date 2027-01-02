namespace ContextEncDec.Archiver;

/// <summary>書庫の中の 1 ファイル。</summary>
public sealed record Entry(string Path, long Size, long Modified, uint Checksum, ContentKind Kind);

/// <summary>書庫の 1 塊の中身。先頭の塊は一覧、後の塊は、種類ごとにつなげたファイルの中身。</summary>
public sealed record Part(List<Entry>? Entries, ContentKind Kind, byte[] Data);

internal sealed class EntryContext : ContextModel<Entry>
{
    private readonly TextModel _path;
    private readonly IntModel _size, _modified;
    private readonly SymbolModel _kind;
    private readonly Kept<int> _lastKind;
    private readonly Kept<long> _last;

    public EntryContext()
    {
        _path = Text(repeats: true);
        _size = Integer(contexts: 3);
        _modified = Integer();
        _kind = Symbols(3, contexts: 3);
        _lastKind = Keep(0);
        _last = Keep(0L);
    }

    public override Entry Code<TC>(ref TC c, Entry v)
    {
        bool read = TC.IsDecoding;
        string path = _path.Code(ref c, read ? "" : v.Path);
        int kind = _kind.Code(ref c, read ? 0 : (int)v.Kind, _lastKind.Value);
        long size = (long)_size.Code(ref c, read ? 0 : (ulong)v.Size, kind);
        long modified = unchecked(_last.Value + _modified.CodeSigned(ref c, read ? 0 : v.Modified - _last.Value));
        uint checksum = c.Raw(read ? 0 : v.Checksum, 32);
        (_lastKind.Value, _last.Value) = (kind, modified);
        return read ? new Entry(path, size, modified, checksum, (ContentKind)kind) : v;
    }
}

/// <summary>ファイルの中身を、混ぜた予想を文脈にして 1 ビットずつ書く。</summary>
internal sealed class ContentContext : ContextModel<byte[]>
{
    private readonly ContentKind _kind;
    private readonly IntModel _length;
    private readonly FlagModel _bit;
    private Predictor? _predictor;

    public ContentContext(ContentKind kind)
    {
        _kind = kind;
        _length = Integer();
        _bit = Flag(Predictor.Levels);
    }

    protected override void OnReset() => _predictor = null;

    public override byte[] Code<TC>(ref TC c, byte[] v)
    {
        int length = checked((int)_length.Code(ref c, (ulong)v.Length));
        c.ReserveBytes(length);
        byte[] bytes = TC.IsDecoding ? new byte[length] : v;
        var p = _predictor ??= new Predictor(_kind);
        for (int i = 0; i < length; i++)
        {
            int value = bytes[i], read = 0;
            for (int k = 7; k >= 0; k--)
            {
                int bit = _bit.Code(ref c, (value >> k & 1) != 0, p.Predict()) ? 1 : 0;
                p.Update(bit);
                read = read << 1 | bit;
            }
            if (TC.IsDecoding) bytes[i] = (byte)read;
        }
        return bytes;
    }
}

internal sealed class PartContext : ContextModel<Part>
{
    private readonly FlagModel _isList;
    private readonly SymbolModel _kind;
    private readonly ListContext<Entry> _entries;
    private readonly ContentContext[] _contents;

    public PartContext()
    {
        _isList = Flag();
        _kind = Symbols(3);
        _entries = Child(new ListContext<Entry>(new EntryContext()));
        _contents = [.. Enum.GetValues<ContentKind>().Select(k => Child(new ContentContext(k)))];
    }

    public override Part Code<TC>(ref TC c, Part v)
    {
        bool read = TC.IsDecoding;
        if (_isList.Code(ref c, !read && v.Entries != null))
            return new Part(_entries.Code(ref c, read ? [] : v.Entries!), default, []);
        int kind = _kind.Code(ref c, read ? 0 : (int)v.Kind);
        return new Part(null, (ContentKind)kind, _contents[kind].Code(ref c, read ? [] : v.Data));
    }
}
