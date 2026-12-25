#:property TargetFramework=net10.0
#:property PublishAot=false
#:project ../../src/ContextEncDec/ContextEncDec.csproj

// 売上 1,000 件を小さくして、元に戻す。
using System.Text.Encodings.Web;
using System.Text.Json;
using ContextEncDec;

List<Sale> sales = MakeSales(1000);

var context = new ListContext<Sale, SaleContext>();
byte[] bytes = ContextCoder.Encode(sales, context);
List<Sale> back = ContextCoder.Decode(bytes, context);

// 書き方の間違いを探す。自分の型でも、試験で必ず呼ぶ。
ContextCoder.Verify(sales, context, (a, b) => a.SequenceEqual(b));

// 日本語を、そのままの文字で書く JSON と比べる。
var json = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
Console.WriteLine($"JSON          : {JsonSerializer.SerializeToUtf8Bytes(sales, json).Length:N0} バイト");
Console.WriteLine($"ContextEncDec : {bytes.Length:N0} バイト");
Console.WriteLine($"元に戻った    : {(back.SequenceEqual(sales) ? "はい" : "いいえ")}");

// 練習用のデータ。同じ国が続きやすく、通貨は国で決まり、価格は商品ごとにほぼ同じ。
static List<Sale> MakeSales(int count)
{
    string[] items = ["りんご", "バナナ", "さくらんぼ", "ぶどう", "メロン"];
    int[] prices = [120, 80, 600, 450, 2800];
    var random = new Random(1);
    var sales = new List<Sale>();
    var country = Country.JP;
    for (int i = 0; i < count; i++)
    {
        if (random.Next(5) == 0) country = (Country)random.Next(3);
        int k = random.Next(items.Length);
        if (random.Next(20) == 0) prices[k] += random.Next(-5, 6);
        sales.Add(new Sale { Id = 1000 + i, Country = country, Currency = (Currency)country, Item = items[k], Price = prices[k] });
    }
    return sales;
}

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

    public SaleContext()
    {
        _id = Integer();
        _country = Symbols(3, contexts: 4);      // 前の国 3 通り + 「前がない」
        _currency = Symbols(3, contexts: 3);     // 国 3 通り
        _item = Text();
        _price = Integer(contexts: 2);           // 初めての商品か、2 回目からか
        _prevId = Keep(0);
        _prevCountry = Keep(3);
        _lastPrice = KeepMap<string, int>();
    }

    // 書くときも読むときも、この 1 つの関数を使う。
    // ヒントには、v の値ではなく、Code が返した値を使う。
    public override Sale Code<TCoder>(ref TCoder c, Sale v)
    {
        int id = _prevId.Value + (int)_id.CodeSigned(ref c, v.Id - _prevId.Value);
        var country = (Country)_country.Code(ref c, (int)v.Country, context: _prevCountry.Value);
        var currency = (Currency)_currency.Code(ref c, (int)v.Currency, context: (int)country);
        string item = _item.Code(ref c, v.Item);
        bool known = _lastPrice.TryGet(item, out int last);
        int price = last + (int)_price.CodeSigned(ref c, v.Price - last, context: known ? 1 : 0);

        _prevId.Value = id;
        _prevCountry.Value = (int)country;
        _lastPrice.Set(item, price);
        return TCoder.IsDecoding ? new Sale { Id = id, Country = country, Currency = currency, Item = item, Price = price } : v;
    }
}

/* 出力
JSON          : 69,175 バイト
ContextEncDec : 500 バイト
元に戻った    : はい
*/
