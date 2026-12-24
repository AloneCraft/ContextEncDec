using System.Numerics;
using ContextEncDec;

namespace ContextEncDec.Probe;

// docs/Usage.md 3.5 節の「場面別の書き方」を、1 つの型にまとめたもの。

public record Address(string City, string? Zip);

public sealed record Everything
{
    public int Kind { get; init; }
    public int Level { get; init; }                 // 17 種類以上
    public uint Amount { get; init; }
    public int? Discount { get; init; }
    public string? Note { get; init; }
    public string Path { get; init; } = "";
    public int[] Samples { get; init; } = [];
    public Address To { get; init; } = new("", null);
    public Address From { get; init; } = new("", null);
    public DateTime At { get; init; }
    public double Rate { get; init; }
    public decimal Tax { get; init; }
    public Guid Key { get; init; }
    public List<Address> Others { get; init; } = [];
    public Dictionary<string, long> Map { get; init; } = [];

    /// <summary>配列や一覧の中身まで比べる。</summary>
    public static bool Same(Everything a, Everything b) =>
        (a.Kind, a.Level, a.Amount, a.Discount, a.Note, a.Path, a.To, a.From, a.Key) == (b.Kind, b.Level, b.Amount, b.Discount, b.Note, b.Path, b.To, b.From, b.Key)
        && a.Samples.SequenceEqual(b.Samples) && a.Others.SequenceEqual(b.Others) && a.Map.SequenceEqual(b.Map)
        && a.At == b.At && a.At.Kind == b.At.Kind
        && BitConverter.DoubleToInt64Bits(a.Rate) == BitConverter.DoubleToInt64Bits(b.Rate)
        && decimal.GetBits(a.Tax).SequenceEqual(decimal.GetBits(b.Tax));
}

public sealed class AddressContext : ContextModel<Address>
{
    private readonly TextModel _city, _zip;
    public AddressContext() { _city = Text(); _zip = Text(); }
    public override Address Code<TC>(ref TC c, Address v)
    {
        string city = _city.Code(ref c, v.City);
        string? zip = _zip.CodeOrNull(ref c, v.Zip);
        return TC.IsDecoding ? new Address(city, zip) : v;
    }
}

public sealed class EverythingContext : ContextModel<Everything>
{
    private readonly SymbolModel _kind, _level, _dateKind;
    private readonly IntModel _amount, _discount, _count, _sample, _ticks, _rate, _tax, _mapCount, _mapValue;
    private readonly FlagModel _hasDiscount, _sameRate;
    private readonly TextModel _note, _path, _mapKey;
    private readonly AddressContext _to;
    private readonly ListContext<Address> _others;
    private readonly Kept<long> _lastTicks, _lastRate;
    private readonly Kept<int> _lastKind;

    public EverythingContext()
    {
        _kind = Symbols(3, contexts: 4);
        _level = Symbols(40, contexts: 3);
        _amount = Integer();
        _hasDiscount = Flag(contexts: 3);
        _discount = Integer(contexts: 16);
        _note = Text(contexts: 3);
        _path = Text(repeats: true);
        _count = Integer();
        _sample = Integer(contexts: 4);
        _to = Child(new AddressContext());
        _dateKind = Symbols(3);
        _ticks = Integer();
        _sameRate = Flag();
        _rate = Integer();
        _tax = Integer(contexts: 4);
        _others = Child(new ListContext<Address, AddressContext>());
        _mapCount = Integer();
        _mapKey = Text();
        _mapValue = Integer();
        _lastTicks = Keep(0L);
        _lastRate = Keep(0L);
        _lastKind = Keep(3);
    }

    public override Everything Code<TC>(ref TC c, Everything v)
    {
        int kind = _kind.Code(ref c, v.Kind, _lastKind.Value);
        int level = _level.Code(ref c, v.Level, kind);
        uint amount = (uint)_amount.Code(ref c, v.Amount);
        int digits = Math.Min(BitOperations.Log2(amount + 1 == 0 ? uint.MaxValue : amount + 1), 15);

        bool has = _hasDiscount.Code(ref c, v.Discount is not null, kind);
        int? discount = has ? (int)_discount.CodeSigned(ref c, v.Discount.GetValueOrDefault(), digits) : null;
        string? note = _note.CodeOrNull(ref c, v.Note, kind);
        string path = _path.Code(ref c, v.Path);

        long n = (long)_count.Code(ref c, TC.IsDecoding ? 0 : (ulong)v.Samples.Length);
        c.Reserve(n, sizeof(int));
        var read = new List<int>();
        int prev = 0;
        for (int i = 0; i < n; i++)
        {
            int x = prev + (int)_sample.CodeSigned(ref c, TC.IsDecoding ? 0 : v.Samples[i] - prev, context: Math.Min(i, 3));
            if (TC.IsDecoding) read.Add(x);
            prev = x;
        }

        Address to = _to.Code(ref c, TC.IsDecoding ? ContextCoder.Blank<Address>() : v.To);
        Address from = _to.Code(ref c, TC.IsDecoding ? ContextCoder.Blank<Address>() : v.From);

        var dateKind = (DateTimeKind)_dateKind.Code(ref c, (int)v.At.Kind);
        long ticks = _lastTicks.Value + _ticks.CodeSigned(ref c, v.At.Ticks - _lastTicks.Value);
        if (TC.IsDecoding && (ulong)ticks > (ulong)DateTime.MaxValue.Ticks) throw new InvalidDataException("時刻が範囲外です。");

        long rate = BitConverter.DoubleToInt64Bits(v.Rate);
        rate = _sameRate.Code(ref c, rate == _lastRate.Value) ? _lastRate.Value : _rate.CodeSigned(ref c, rate);

        Span<int> tax = stackalloc int[4];
        decimal.GetBits(v.Tax, tax);
        for (int i = 0; i < 4; i++) tax[i] = (int)_tax.CodeSigned(ref c, tax[i], i);
        decimal taxValue = v.Tax;
        if (TC.IsDecoding)
        {
            try { taxValue = new decimal(tax); }
            catch (ArgumentException e) { throw new InvalidDataException("decimal として正しくありません。", e); }
        }

        Span<byte> key = stackalloc byte[16];
        v.Key.TryWriteBytes(key);
        for (int i = 0; i < 16; i += 4)
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(key[i..], c.Raw(System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(key[i..]), 32));

        var others = _others.Code(ref c, TC.IsDecoding ? ContextCoder.Blank<List<Address>>() : v.Others);

        long pairs = (long)_mapCount.Code(ref c, TC.IsDecoding ? 0 : (ulong)v.Map.Count);
        c.Reserve(pairs, 40);
        var map = new Dictionary<string, long>();
        if (TC.IsDecoding)
        {
            for (long i = 0; i < pairs; i++)
            {
                string k = _mapKey.Code(ref c, "");
                if (!map.TryAdd(k, _mapValue.CodeSigned(ref c, 0))) throw new InvalidDataException("同じ鍵が 2 回あります。");
            }
        }
        else foreach (var (k, x) in v.Map) { _mapKey.Code(ref c, k); _mapValue.CodeSigned(ref c, x); }

        _lastKind.Value = kind; _lastTicks.Value = ticks; _lastRate.Value = rate;
        return TC.IsDecoding
            ? new Everything
            {
                Kind = kind, Level = level, Amount = amount, Discount = discount, Note = note, Path = path, Samples = [.. read],
                To = to, From = from, At = new DateTime(ticks, dateKind), Rate = BitConverter.Int64BitsToDouble(rate), Tax = taxValue,
                Key = new Guid(key), Others = others, Map = map,
            }
            : v;
    }
}

public sealed class Node
{
    public int Value { get; set; }
    public List<Node> Children { get; set; } = [];

    /// <summary>枝分かれのない、決まった深さの木。</summary>
    public static Node Chain(int nodes)
    {
        var node = new Node { Value = nodes };
        for (int i = nodes - 1; i > 0; i--) node = new Node { Value = i, Children = [node] };
        return node;
    }

    public static bool Same(Node a, Node b) =>
        a.Value == b.Value && a.Children.Count == b.Children.Count && a.Children.Zip(b.Children).All(p => Same(p.First, p.Second));
}

/// <summary>自分自身を含む型。</summary>
public sealed class NodeContext(int maxDepth = 0) : NodeContextBase
{
    public override ContextLimits Limits => new(0, maxDepth);
}

public abstract class NodeContextBase : ContextModel<Node>
{
    private readonly IntModel _value, _count;
    protected NodeContextBase() { _value = Integer(); _count = Integer(); }
    public override Node Code<TC>(ref TC c, Node v)
    {
        int value = (int)_value.CodeSigned(ref c, v.Value);
        int n = (int)_count.Code(ref c, TC.IsDecoding ? 0 : (ulong)v.Children.Count);
        c.Reserve(n, 8 + ContextCoder.ObjectBytes<Node>());
        var children = TC.IsDecoding ? [] : v.Children;
        for (int i = 0; i < n; i++)
        {
            Node child = Nested(ref c, this, TC.IsDecoding ? ContextCoder.Blank<Node>() : children[i]);
            if (TC.IsDecoding) children.Add(child);
        }
        return TC.IsDecoding ? new Node { Value = value, Children = children } : v;
    }
}

/// <summary>番号の列。件数は、列ごとに先に書く。</summary>
public sealed class NumbersContext : ContextModel<(int Count, int[] Values)>
{
    private readonly IntModel _count, _length;
    private readonly NumberModel _number;
    public NumbersContext(NumberStyle style, int learnedBits = 12) { _count = Integer(); _length = Integer(); _number = Number(style, 1, learnedBits); }
    public override (int Count, int[] Values) Code<TC>(ref TC c, (int Count, int[] Values) v)
    {
        ulong count = _count.Code(ref c, (ulong)v.Count);
        if (count > int.MaxValue) throw new InvalidDataException("件数が範囲外です。");
        long n = (long)_length.Code(ref c, TC.IsDecoding ? 0 : (ulong)v.Values.Length);
        c.Reserve(n, sizeof(int));
        List<int> read = TC.IsDecoding ? [] : null!;
        for (int i = 0; i < n; i++)
        {
            int x = _number.Code(ref c, TC.IsDecoding ? 0 : v.Values[i], (int)count);
            if (TC.IsDecoding) read.Add(x);
        }
        return TC.IsDecoding ? ((int)count, read.ToArray()) : v;
    }
}

/// <summary>文字列 1 つ。一覧の要素に使う。</summary>
public sealed class WordContext(bool repeats) : WordContextBase(repeats);

public abstract class WordContextBase : ContextModel<string?>
{
    private readonly TextModel _text;
    protected WordContextBase(bool repeats) => _text = Text(repeats: repeats);
    public override string? Code<TC>(ref TC c, string? v) => _text.CodeOrNull(ref c, v);
}
