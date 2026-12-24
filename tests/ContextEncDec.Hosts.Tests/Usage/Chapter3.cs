// 使い方(docs/Usage.md)のコードを、そのまま写したもの。UsageTests が、文書と同じかを確かめる。
using System.Numerics;
using ContextEncDec;

namespace ContextEncDec.Hosts.Tests.Usage;

public enum Country : byte { JP, US, DE }
public enum Currency : byte { JPY, USD, EUR }

public record Sale
{
    public int Id { get; set; }
    public Country Country { get; set; }
    public Currency Currency { get; set; }
    public string Item { get; set; } = "";
    public int Price { get; set; }
}

public sealed class SaleContext : ContextModel<Sale>
{
    // ① 項目ごとの表
    private readonly IntModel _id, _price;
    private readonly SymbolModel _country, _currency;
    private readonly TextModel _item;

    // ② 次のレコードへ持ち越す値
    private readonly Kept<int> _prevId, _prevCountry;
    private readonly KeptMap<string, int> _lastPrice;
    private const int None = 3;                     // 直前のレコードがないことを表す番号

    public SaleContext()
    {
        _id       = Integer();
        _country  = Symbols(3, contexts: 4);        // 直前のレコードの国 3 通り + 直前なし
        _currency = Symbols(3, contexts: 3);        // 同じレコードの国 3 通り
        _item     = Text();
        _price    = Integer(contexts: 2);           // 前回価格を知っているかどうかで 2 通り

        _prevId      = Keep(0);                     // かっこの中は、1 通の最初の値
        _prevCountry = Keep(None);
        _lastPrice   = KeepMap<string, int>();
    }

    // ③ 符号化と復号
    public override Sale Code<TCoder>(ref TCoder c, Sale v)
    {
        // 直前のレコードとの差
        int id = _prevId.Value + (int)_id.CodeSigned(ref c, v.Id - _prevId.Value);

        // 直前のレコードの同じ項目
        var country = (Country)_country.Code(ref c, (int)v.Country, context: _prevCountry.Value);

        // 同じレコードで先に書いた項目(v.Country ではなく country を使う)
        var currency = (Currency)_currency.Code(ref c, (int)v.Currency, context: (int)country);

        // 文字列は「前に出たか」「直前の文字」を自動で手がかりにする
        string item = _item.Code(ref c, v.Item);

        // 同じ商品の前回価格との差
        bool known = _lastPrice.TryGet(item, out int last);
        int price = last + (int)_price.CodeSigned(ref c, v.Price - last, context: known ? 1 : 0);

        // 次のレコードのために覚える(v ではなく、返ってきた値を覚える)
        _prevId.Value = id; _prevCountry.Value = (int)country; _lastPrice.Set(item, price);

        return TCoder.IsDecoding
            ? new Sale { Id = id, Country = country, Currency = currency, Item = item, Price = price }
            : v;
    }
}

public sealed class SaleContext2 : ContextModel<Sale>
{
    public override byte Plan => 2;                          // 1〜252。書かなければ 1
    public override ContextModel<Sale>? ForPlan(byte plan)   // 古いデータを読むモデル
        => plan == 1 ? new SaleContext() : null;
    // …
    private readonly SaleContext _sale;                      // 中身は前と同じで、直前に印を 1 つ足した書き方
    private readonly FlagModel _mark;
    public SaleContext2() { _sale = Child(new SaleContext()); _mark = Flag(); }
    public override Sale Code<TCoder>(ref TCoder c, Sale v) { _mark.Code(ref c, true); return _sale.Code(ref c, v); }
}

public sealed class SaleContext3 : ContextModel<Sale>
{
    private readonly SaleContext2 _sale;
    public SaleContext3() => _sale = Child(new SaleContext2());
    public override byte Plan => 3;
    public override ContextModel<Sale>? ForPlan(byte plan)
        => plan switch { 1 => new SaleContext(), 2 => new SaleContext2(), _ => null };
    public override Sale Code<TCoder>(ref TCoder c, Sale v) => _sale.Code(ref c, v);
}

public enum Kind : byte { Shop, Web, Phone }
public record Address(string City, int Zip);

/// <summary>3.5 節の書き方を、1 つの型にまとめたもの。</summary>
public record Order
{
    public Kind Kind { get; init; }
    public int Amount { get; init; }
    public int? Discount { get; init; }
    public Country Country { get; init; }
    public int[] Samples { get; init; } = [];
    public required Address To { get; init; }
    public string Path { get; init; } = "";
}

public sealed class AddressContext : ContextModel<Address>
{
    private readonly TextModel _city;
    private readonly IntModel _zip;
    public AddressContext() { _city = Text(); _zip = Integer(); }
    public override Address Code<TCoder>(ref TCoder c, Address v)
    {
        string city = _city.Code(ref c, v.City);
        int zip = (int)_zip.CodeSigned(ref c, v.Zip);
        return TCoder.IsDecoding ? new Address(city, zip) : v;
    }
}

public sealed class OrderContext : ContextModel<Order>
{
    private readonly SymbolModel _kind, _country;
    private readonly FlagModel _hasDiscount;
    private readonly IntModel _amount, _discount, _count, _sample;
    private readonly AddressContext _to;
    private readonly TextModel _path;
    private readonly Kept<int> _prevCountry;

    public OrderContext()
    {
        _kind = Symbols(3);
        _amount = Integer();
        _prevCountry = Keep(3);
        _hasDiscount = Flag(contexts: 3);          // kind の 3 通り
        _discount    = Integer(contexts: 16);      // digits の 16 通り(下の「大きい数」)
        _country = Symbols(3, contexts: 3 * 4);    // kind の 3 通り × 直前の国(なしを含む)4 通り
        _count  = Integer();
        _sample = Integer(contexts: 4);            // 0、1、2、3 番目以降の 4 通り
        _to = Child(new AddressContext());
        _path = Text(repeats: true);
    }

    public override Order Code<TCoder>(ref TCoder c, Order v)
    {
        var kind = (Kind)_kind.Code(ref c, (int)v.Kind);
        int amount = (int)_amount.Code(ref c, (ulong)v.Amount);
        int digits = Math.Min(BitOperations.Log2((uint)amount + 1), 15);   // 0〜15 の 16 通り
        bool has = _hasDiscount.Code(ref c, v.Discount is not null, (int)kind);
        int? discount = has ? (int)_discount.Code(ref c, (ulong)v.Discount.GetValueOrDefault(), digits) : null;
        var country = (Country)_country.Code(ref c, (int)v.Country, (int)kind * 4 + _prevCountry.Value);
        _prevCountry.Value = (int)country;
        long n = (long)_count.Code(ref c, TCoder.IsDecoding ? 0 : (ulong)v.Samples.Length);
        c.Reserve(n, sizeof(int));                 // 件数と 1 件の大きさを申告する。大きすぎれば例外
        var read = new List<int>();
        int prev = 0;
        for (int i = 0; i < n; i++)
        {
            int x = prev + (int)_sample.CodeSigned(ref c, TCoder.IsDecoding ? 0 : v.Samples[i] - prev, context: Math.Min(i, 3));
            if (TCoder.IsDecoding) read.Add(x);
            prev = x;
        }
        int[] samples = TCoder.IsDecoding ? read.ToArray() : v.Samples;
        Address to = _to.Code(ref c, TCoder.IsDecoding ? ContextCoder.Blank<Address>() : v.To);
        string path = _path.Code(ref c, v.Path);
        return TCoder.IsDecoding ? new Order { Kind = kind, Amount = amount, Discount = discount, Country = country, Samples = samples, To = to, Path = path } : v;
    }
}

public sealed class Node
{
    public int Value { get; set; }
    public List<Node> Children { get; set; } = [];
}

public sealed class NodeContext : ContextModel<Node>
{
    private readonly IntModel _value, _count;
    public NodeContext() { _value = Integer(); _count = Integer(); }
    public override Node Code<TCoder>(ref TCoder c, Node v)
    {
        int value = (int)_value.CodeSigned(ref c, v.Value);
        int n = (int)_count.Code(ref c, TCoder.IsDecoding ? 0 : (ulong)v.Children.Count);
        c.Reserve(n, 8 + ContextCoder.ObjectBytes<Node>());
        var children = TCoder.IsDecoding ? [] : v.Children;
        for (int i = 0; i < n; i++)
        {
            Node child = Nested(ref c, this, TCoder.IsDecoding ? ContextCoder.Blank<Node>() : children[i]);
            if (TCoder.IsDecoding) children.Add(child);
        }
        return TCoder.IsDecoding ? new Node { Value = value, Children = children } : v;
    }
}
