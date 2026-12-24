using System.Runtime.CompilerServices;
using MemoryPack;
using ApexPack;
namespace ContextEncDec;

public enum Country : byte { JP, US, DE, FR, UK, CN, KR, BR }
public enum Currency : byte { JPY, USD, EUR, GBP, CNY, KRW, BRL }
public enum Status : byte { New, Paid, Packed, Shipped, Done, Cancelled }

[MemoryPackable, Packable]
public partial class Order
{
    public long Id { get; set; }
    public long TimeSeconds { get; set; }
    public int CustomerId { get; set; }
    public Country Country { get; set; }
    public Currency Currency { get; set; }
    public string Sku { get; set; } = "";
    public int UnitPrice { get; set; }
    public int Quantity { get; set; }
    public Status Status { get; set; }
    public bool Paid { get; set; }
}

/// <summary>手書きの文脈モデル。符号化と復号を1つの関数で書く。</summary>
public sealed class OrderContext : ContextModel<Order>
{
    private readonly IntModel _id, _time, _customer, _price, _quantity;
    private readonly SymbolModel _country, _currency, _status;
    private readonly TextModel _sku;
    private readonly FlagModel _paid;

    // 直前のレコードから持ち越す文脈
    private readonly KeptMap<string, int> _lastPrice;
    private readonly Kept<long> _prevId, _prevTime;
    private readonly Kept<int> _prevStatus;

    public OrderContext()
    {
        _id = Integer(); _time = Integer(); _customer = Integer();
        _country  = Symbols(8, contexts: 512);   // 文脈 = 顧客
        _currency = Symbols(7, contexts: 8);     // 文脈 = 国
        _sku      = Text();
        _price    = Integer(contexts: 2);        // 文脈 = 前回価格があるか
        _quantity = Integer(contexts: 8);        // 文脈 = 商品番号の先頭文字
        _status   = Symbols(6, contexts: 7);     // 文脈 = 直前のレコードの状態(6 = 直前がない)
        _paid     = Flag(contexts: 6);           // 文脈 = 状態
        _prevId = Keep(0L); _prevTime = Keep(0L); _prevStatus = Keep(6); _lastPrice = KeepMap<string, int>();
    }

    public override Order Code<TCoder>(ref TCoder c, Order v)
    {
        long id       = _prevId.Value   + _id.CodeSigned(ref c, v.Id - _prevId.Value);
        long time     = _prevTime.Value + _time.CodeSigned(ref c, v.TimeSeconds - _prevTime.Value);
        int customer  = (int)_customer.Code(ref c, (ulong)v.CustomerId);
        var country   = (Country)_country.Code(ref c, (int)v.Country, customer & 511);
        var currency  = (Currency)_currency.Code(ref c, (int)v.Currency, (int)country);
        string sku    = _sku.Code(ref c, v.Sku);
        bool known    = _lastPrice.TryGet(sku, out int last);
        int price     = last + (int)_price.CodeSigned(ref c, v.UnitPrice - last, known ? 1 : 0);
        int quantity  = (int)_quantity.Code(ref c, (ulong)v.Quantity, sku.Length > 0 ? sku[0] & 7 : 0);
        var status    = (Status)_status.Code(ref c, (int)v.Status, _prevStatus.Value);
        bool paid     = _paid.Code(ref c, v.Paid, (int)status);

        _prevId.Value = id; _prevTime.Value = time; _prevStatus.Value = (int)status; _lastPrice.Set(sku, price);

        return TCoder.IsDecoding
            ? new Order { Id = id, TimeSeconds = time, CustomerId = customer, Country = country, Currency = currency,
                          Sku = sku, UnitPrice = price, Quantity = quantity, Status = status, Paid = paid }
            : v;
    }
}

/// <summary>構造だけを使い、項目間・レコード間の文脈を使わない比較対象。</summary>
public sealed class OrderPlain : ContextModel<Order>
{
    private readonly IntModel _id, _time, _customer, _price, _quantity; private readonly SymbolModel _country, _currency, _status; private readonly TextModel _sku; private readonly FlagModel _paid;
    public OrderPlain() { _id = Integer(); _time = Integer(); _customer = Integer(); _price = Integer(); _quantity = Integer(); _country = Symbols(8); _currency = Symbols(7); _status = Symbols(6); _sku = Text(); _paid = Flag(); }
    public override Order Code<TC>(ref TC c, Order v) => new Order {
        Id = (long)_id.Code(ref c, (ulong)v.Id), TimeSeconds = (long)_time.Code(ref c, (ulong)v.TimeSeconds), CustomerId = (int)_customer.Code(ref c, (ulong)v.CustomerId),
        Country = (Country)_country.Code(ref c, (int)v.Country), Currency = (Currency)_currency.Code(ref c, (int)v.Currency), Sku = _sku.Code(ref c, v.Sku),
        UnitPrice = (int)_price.Code(ref c, (ulong)v.UnitPrice), Quantity = (int)_quantity.Code(ref c, (ulong)v.Quantity), Status = (Status)_status.Code(ref c, (int)v.Status), Paid = _paid.Code(ref c, v.Paid) };
}

public static class OrderData
{
    public static List<Order> Make(int n, int seed = 1)
    {
        var r = new Random(seed); var list = new List<Order>(n);
        var custCountry = Enumerable.Range(0, 500).Select(_ => (Country)(int)(8 * Math.Pow(r.NextDouble(), 2))).ToArray();
        var skus = Enumerable.Range(0, 300).Select(i => $"{(char)('A' + i % 26)}{(char)('A' + r.Next(26))}-{r.Next(1000, 9999)}").ToArray();
        var prices = skus.Select(_ => (int)Math.Exp(4 + 6 * r.NextDouble())).ToArray();
        Currency[] cur = [Currency.JPY, Currency.USD, Currency.EUR, Currency.EUR, Currency.GBP, Currency.CNY, Currency.KRW, Currency.BRL];
        long id = 1_000_000, t = 63_900_000_000; var st = Status.New;
        for (int i = 0; i < n; i++)
        {
            id += 1 + (r.NextDouble() < 0.1 ? r.Next(1, 4) : 0); t += (long)(-30 * Math.Log(1 - r.NextDouble()));
            int c = (int)(500 * Math.Pow(r.NextDouble(), 3)), s = (int)(300 * Math.Pow(r.NextDouble(), 2.5));
            var country = custCountry[c]; if (r.NextDouble() < 0.02) country = (Country)r.Next(8);
            var currency = cur[(int)country]; if (r.NextDouble() < 0.02) currency = Currency.USD;
            if (r.NextDouble() < 0.3) st = (Status)r.Next(6);
            if (r.NextDouble() < 0.02) prices[s] = prices[s] * r.Next(90, 111) / 100 + 1;
            list.Add(new Order { Id = id, TimeSeconds = t, CustomerId = c, Country = country, Currency = currency, Sku = skus[s], UnitPrice = prices[s],
                Quantity = 1 + (int)(-(1 + s % 26 % 4) * Math.Log(1 - r.NextDouble())), Status = st, Paid = st is not (Status.New or Status.Cancelled) || r.NextDouble() < 0.05 });
        }
        return list;
    }
}
