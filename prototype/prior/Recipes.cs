using System.Numerics;
using ContextEncDec;
using MemoryPack;
namespace Demo;

public enum Kind : byte { Normal, Sale, Return }
[MemoryPackable] public partial record Address(string City, int Zip);
[MemoryPackable] public partial class Line
{
    public required Kind Kind { get; init; }
    public Country Country { get; init; }
    public int Amount { get; init; }
    public int? Discount { get; init; }
    public byte Tax { get; init; }
    public int[] Samples { get; init; } = [];
    public required Address To { get; init; }
}

public sealed class AddressContext : ContextModel<Address>
{
    private readonly TextModel _city; private readonly IntModel _zip; private readonly Dictionary<string, int> _lastZip = new();
    public AddressContext() { _city = Text(); _zip = Integer(contexts: 2); }
    protected override void OnReset() => _lastZip.Clear();
    public override Address Code<TCoder>(ref TCoder c, Address v)
    {
        string city = _city.Code(ref c, v.City);
        bool known = _lastZip.TryGetValue(city, out int last);
        int zip = last + (int)_zip.CodeSigned(ref c, v.Zip - last, known ? 1 : 0);
        _lastZip[city] = zip;
        return TCoder.IsDecoding ? new Address(city, zip) : v;
    }
}

public sealed class LineContext : ContextModel<Line>
{
    private const int MaxSamples = 10_000;
    private readonly SymbolModel _kind, _country, _tax; private readonly IntModel _amount, _discount, _count, _sample; private readonly FlagModel _hasDiscount; private readonly AddressContext _to;
    private Kind _prevKind; private Country _prevCountry;

    public LineContext()
    {
        _kind = Symbols(3, contexts: 3); _country = Symbols(3, contexts: 3 * 3);
        _amount = Integer(contexts: 3); _hasDiscount = Flag(contexts: 3); _discount = Integer(contexts: 16);
        _tax = Symbols(256, contexts: 3); _count = Integer(); _sample = Integer(contexts: 4); _to = Child(new AddressContext());
    }
    protected override void OnReset() { _prevKind = 0; _prevCountry = 0; }

    public override Line Code<TCoder>(ref TCoder c, Line v)
    {
        var kind = (Kind)_kind.Code(ref c, (int)v.Kind, (int)_prevKind);

        // 2 つの文脈の組
        var country = (Country)_country.Code(ref c, (int)v.Country, (int)kind * 3 + (int)_prevCountry);

        int amount = (int)_amount.Code(ref c, (ulong)v.Amount, (int)kind);

        // null: 有無を先に書く
        bool has = _hasDiscount.Code(ref c, v.Discount is not null, (int)kind);
        // 大きい数は、けた数に丸めてから文脈にする
        int digits = Math.Min(BitOperations.Log2((uint)amount + 1), 15);
        int? discount = has ? (int)_discount.Code(ref c, (ulong)v.Discount.GetValueOrDefault(), digits) : null;

        byte tax = (byte)_tax.Code(ref c, v.Tax, (int)country);

        // 配列: 件数、要素の順。復号時の見本 v は配列が null なので、参照する前に IsDecoding を見る
        ulong n = _count.Code(ref c, TCoder.IsDecoding ? 0 : (ulong)v.Samples.Length);
        if (n > MaxSamples) throw new InvalidDataException("件数が多すぎます。");
        int[] samples = TCoder.IsDecoding ? new int[n] : v.Samples;
        int prev = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            int x = prev + (int)_sample.CodeSigned(ref c, samples[i] - prev, context: Math.Min(i, 3));
            if (TCoder.IsDecoding) samples[i] = x;
            prev = x;
        }

        // 入れ子の型
        Address to = _to.Code(ref c, TCoder.IsDecoding ? ContextCoder.Blank<Address>() : v.To);

        _prevKind = kind; _prevCountry = country;
        return TCoder.IsDecoding
            ? new Line { Kind = kind, Country = country, Amount = amount, Discount = discount, Tax = tax, Samples = samples, To = to }
            : v;
    }
}

public static class Recipes
{
    public static void Run()
    {
        var r = new Random(3); string[] city = ["Tokyo", "Osaka", "Berlin", "Boston"]; var l = new List<Line>();
        for (int i = 0; i < 2000; i++) { var k = (Kind)(r.Next(10) switch { < 7 => 0, < 9 => 1, _ => 2 }); int a = r.Next(1, 1 << r.Next(1, 20)), s = r.Next(1000); int z = r.Next(4); var smp = new int[r.Next(0, 9)]; for (int j = 0; j < smp.Length; j++) smp[j] = s += r.Next(-3, 4);
            l.Add(new Line { Kind = k, Country = (Country)r.Next(3), Amount = a, Discount = k == Kind.Sale ? a / 10 : null, Tax = (byte)(r.Next(3) == 0 ? 8 : 10), Samples = smp, To = new Address(city[z], 1000 * (z + 1)) }); }
        var m = new ListContext<Line, LineContext>(); ContextCoder.Verify(l, m); var x = ContextCoder.Encode(l, m); var b = ContextCoder.Decode(x, m);
        byte[] raw = MemoryPackSerializer.Serialize(l); Console.WriteLine($"書き方の型: MemoryPack {raw.Length} → {x.Length} B 往復 {MemoryPackSerializer.Serialize(b).AsSpan().SequenceEqual(raw)}");
        foreach (var bad in new[] { -5, int.MinValue }) { var one = new List<Line> { new() { Kind = 0, Amount = bad, To = new("A", 1) } }; var o = ContextCoder.Decode(ContextCoder.Encode(one, m), m)[0].Amount; Console.WriteLine($"負の数を Code(ulong) に渡した場合: {bad} → {o}"); }
        try { ContextCoder.Encode([new Line { Kind = (Kind)9, To = new("A", 1) }], m); } catch (InvalidDataException e) { Console.WriteLine($"未定義の enum: {e.Message}"); }
    }
}
