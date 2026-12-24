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
    private readonly TextModel _city; private readonly IntModel _zip; private readonly KeptMap<string, int> _lastZip;
    public AddressContext() { _city = Text(); _zip = Integer(contexts: 2); _lastZip = KeepMap<string, int>(); }
    public override Address Code<TCoder>(ref TCoder c, Address v)
    {
        string city = _city.Code(ref c, v.City);
        bool known = _lastZip.TryGet(city, out int last);
        int zip = last + (int)_zip.CodeSigned(ref c, v.Zip - last, known ? 1 : 0);
        _lastZip.Set(city, zip);
        return TCoder.IsDecoding ? new Address(city, zip) : v;
    }
}

public sealed class LineContext : ContextModel<Line>
{
    private readonly SymbolModel _kind, _country, _tax; private readonly IntModel _amount, _discount, _count, _sample; private readonly FlagModel _hasDiscount; private readonly AddressContext _to;
    private readonly Kept<int> _prevKind, _prevCountry;

    public LineContext()
    {
        _kind = Symbols(3, contexts: 4); _country = Symbols(3, contexts: 3 * 4); _prevKind = Keep(3); _prevCountry = Keep(3);
        _amount = Integer(contexts: 3); _hasDiscount = Flag(contexts: 3); _discount = Integer(contexts: 16);
        _tax = Symbols(256, contexts: 3); _count = Integer(); _sample = Integer(contexts: 4); _to = Child(new AddressContext());
    }

    public override Line Code<TCoder>(ref TCoder c, Line v)
    {
        var kind = (Kind)_kind.Code(ref c, (int)v.Kind, _prevKind.Value);

        // 2 つの文脈の組
        var country = (Country)_country.Code(ref c, (int)v.Country, (int)kind * 4 + _prevCountry.Value);

        int amount = (int)_amount.Code(ref c, (ulong)v.Amount, (int)kind);

        // null: 有無を先に書く
        bool has = _hasDiscount.Code(ref c, v.Discount is not null, (int)kind);
        // 大きい数は、けた数に丸めてから文脈にする
        int digits = Math.Min(BitOperations.Log2((uint)amount + 1), 15);
        int? discount = has ? (int)_discount.Code(ref c, (ulong)v.Discount.GetValueOrDefault(), digits) : null;

        byte tax = (byte)_tax.Code(ref c, v.Tax, (int)country);

        // 配列: 件数、要素の順。復号時の見本 v は配列が null なので、参照する前に IsDecoding を見る
        long n = (long)_count.Code(ref c, TCoder.IsDecoding ? 0 : (ulong)v.Samples.Length);
        c.Reserve(n, sizeof(int));                                       // 確保の前に、上限を超えないか確かめる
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

        _prevKind.Value = (int)kind; _prevCountry.Value = (int)country;
        return TCoder.IsDecoding
            ? new Line { Kind = kind, Country = country, Amount = amount, Discount = discount, Tax = tax, Samples = samples, To = to }
            : v;
    }
}

public static class Recipes
{
    public static void Run()
    {
        var r = new Random(3); string[] city = ["東京", "大阪", "Berlin", "Boston"]; var l = new List<Line>();
        for (int i = 0; i < 2000; i++) { var k = (Kind)(r.Next(10) switch { < 7 => 0, < 9 => 1, _ => 2 }); int a = r.Next(1, 1 << r.Next(1, 20)), s = r.Next(1000); int z = r.Next(4); var smp = new int[r.Next(0, 9)]; for (int j = 0; j < smp.Length; j++) smp[j] = s += r.Next(-3, 4);
            l.Add(new Line { Kind = k, Country = (Country)r.Next(3), Amount = a, Discount = k == Kind.Sale ? a / 10 : null, Tax = (byte)(r.Next(3) == 0 ? 8 : 10), Samples = smp, To = new Address(city[z], 1000 * (z + 1)) }); }
        var m = new ListContext<Line, LineContext>(); ContextCoder.Verify(l, m, (a, b) => MemoryPackSerializer.Serialize(a).AsSpan().SequenceEqual(MemoryPackSerializer.Serialize(b))); var x = ContextCoder.Encode(l, m); var b = ContextCoder.Decode(x, m);
        byte[] raw = MemoryPackSerializer.Serialize(l); Console.WriteLine($"書き方の型: MemoryPack {raw.Length} → {x.Length} B 往復 {MemoryPackSerializer.Serialize(b).AsSpan().SequenceEqual(raw)}");
        foreach (var bad in new[] { -5, int.MinValue }) { var one = new List<Line> { new() { Kind = 0, Amount = bad, To = new("A", 1) } }; var o = ContextCoder.Decode(ContextCoder.Encode(one, m), m)[0].Amount; Console.WriteLine($"負の数を Code(ulong) に渡した場合: {bad} → {o}"); }
        try { ContextCoder.Encode([new Line { Kind = (Kind)9, To = new("A", 1) }], m); } catch (InvalidDataException e) { Console.WriteLine($"未定義の enum: {e.Message}"); }
    }
}
