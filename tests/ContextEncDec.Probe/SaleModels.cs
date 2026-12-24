using ContextEncDec;

namespace ContextEncDec.Probe;

// docs/Usage.md 3.1 節の完成形と同じもの。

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
    private readonly IntModel _id, _price;
    private readonly SymbolModel _country, _currency;
    private readonly TextModel _item;
    private readonly Kept<int> _prevId, _prevCountry;
    private readonly KeptMap<string, int> _lastPrice;
    private const int None = 3;

    public SaleContext()
    {
        _id = Integer();
        _country = Symbols(3, contexts: 4);
        _currency = Symbols(3, contexts: 3);
        _item = Text();
        _price = Integer(contexts: 2);
        _prevId = Keep(0);
        _prevCountry = Keep(None);
        _lastPrice = KeepMap<string, int>();
    }

    public override Sale Code<TCoder>(ref TCoder c, Sale v)
    {
        int id = _prevId.Value + (int)_id.CodeSigned(ref c, v.Id - _prevId.Value);
        var country = (Country)_country.Code(ref c, (int)v.Country, context: _prevCountry.Value);
        var currency = (Currency)_currency.Code(ref c, (int)v.Currency, context: (int)country);
        string item = _item.Code(ref c, v.Item);
        bool known = _lastPrice.TryGet(item, out int last);
        int price = last + (int)_price.CodeSigned(ref c, v.Price - last, context: known ? 1 : 0);
        _prevId.Value = id; _prevCountry.Value = (int)country; _lastPrice.Set(item, price);
        return TCoder.IsDecoding
            ? new Sale { Id = id, Country = country, Currency = currency, Item = item, Price = price }
            : v;
    }
}
