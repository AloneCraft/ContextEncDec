using System.Buffers;
using ApexPack;
using ContextEncDec;
using MemoryPack;

namespace Demo;

public enum Country : byte { JP, US, DE }
public enum Currency : byte { JPY, USD, EUR }

[MemoryPackable, Packable]
public partial class Sale
{
    public int Id { get; set; }
    public Country Country { get; set; }
    public Currency Currency { get; set; }
    public string Item { get; set; } = "";
    public int Price { get; set; }
}

// 文脈なし
public sealed class SalePlain : ContextModel<Sale>
{
    private readonly IntModel _id, _price;
    private readonly SymbolModel _country, _currency;
    private readonly TextModel _item;

    public SalePlain()
    {
        _id = Integer(); _country = Symbols(3); _currency = Symbols(3); _item = Text(); _price = Integer();
    }

    public override Sale Code<TCoder>(ref TCoder c, Sale v)
    {
        int id       = (int)_id.Code(ref c, (ulong)v.Id);
        var country  = (Country)_country.Code(ref c, (int)v.Country);
        var currency = (Currency)_currency.Code(ref c, (int)v.Currency);
        string item  = _item.Code(ref c, v.Item);
        int price    = (int)_price.Code(ref c, (ulong)v.Price);

        return TCoder.IsDecoding
            ? new Sale { Id = id, Country = country, Currency = currency, Item = item, Price = price }
            : v;
    }
}

// 文脈あり
public sealed class SaleContext : ContextModel<Sale>
{
    private readonly IntModel _id, _price;
    private readonly SymbolModel _country, _currency;
    private readonly TextModel _item;

    // 次のレコードへ持ち越す値
    private readonly Dictionary<string, int> _lastPrice = new();
    private int _prevId;
    private Country _prevCountry;

    public SaleContext()
    {
        _id       = Integer();
        _country  = Symbols(3, contexts: 3);     // 直前のレコードの国ごとに 3 通り
        _currency = Symbols(3, contexts: 3);     // 同じレコードの国ごとに 3 通り
        _item     = Text();
        _price    = Integer(contexts: 2);        // 前回価格を知っているかどうかで 2 通り
    }

    protected override void OnReset() { _lastPrice.Clear(); _prevId = 0; _prevCountry = 0; }

    public override Sale Code<TCoder>(ref TCoder c, Sale v)
    {
        // 1. 直前のレコードとの差
        int id = _prevId + (int)_id.CodeSigned(ref c, v.Id - _prevId);

        // 2. 直前のレコードの同じ項目
        var country = (Country)_country.Code(ref c, (int)v.Country, context: (int)_prevCountry);

        // 3. 同じレコードで先に書いた項目(v.Country ではなく country を使う)
        var currency = (Currency)_currency.Code(ref c, (int)v.Currency, context: (int)country);

        // 4. 文字列は型の中で「前に出たか」「直前の文字」を文脈にする
        string item = _item.Code(ref c, v.Item);

        // 5. 同じ商品の前回価格との差
        bool known = _lastPrice.TryGetValue(item, out int last);
        int price = last + (int)_price.CodeSigned(ref c, v.Price - last, context: known ? 1 : 0);

        // 次のレコードのために覚える(符号化でも復号でも同じ値になる)
        _prevId = id; _prevCountry = country; _lastPrice[item] = price;

        return TCoder.IsDecoding
            ? new Sale { Id = id, Country = country, Currency = currency, Item = item, Price = price }
            : v;
    }
}

[MemoryPackable, Packable]
public partial class Report
{
    public string Title { get; set; } = "";

    [ContextPack<List<Sale>, ListContext<Sale, SaleContext>>]                                 // MemoryPack 用
    [Formatter(typeof(ApexContextFormatter<List<Sale>, ListContext<Sale, SaleContext>>))]     // ApexPack 用
    public List<Sale>? Sales { get; set; }

    public int Checksum { get; set; }
}

public static class Samples
{
    static List<Sale> MakeSales(int n)
    {
        string[] items = ["りんご".Length > 0 ? "apple" : "", "banana", "cherry", "grape", "melon"]; int[] prices = [120, 80, 600, 450, 2800]; var r = new Random(1); var l = new List<Sale>(); var country = Country.JP;
        for (int i = 0; i < n; i++) { if (r.Next(5) == 0) country = (Country)r.Next(3); int k = r.Next(items.Length); if (r.Next(20) == 0) prices[k] += r.Next(-5, 6); l.Add(new Sale { Id = 1000 + i, Country = country, Currency = (Currency)country, Item = items[k], Price = prices[k] }); }
        return l;
    }
    static bool Same(List<Sale> a, List<Sale>? b) => MemoryPackSerializer.Serialize(a).AsSpan().SequenceEqual(MemoryPackSerializer.Serialize(b));

    public static void Run()
    {
        var sales = MakeSales(1000);

        // 基本
        var context = new ListContext<Sale, SaleContext>();
        byte[] bytes = ContextCoder.Encode(sales, context);
        List<Sale> back = ContextCoder.Decode(bytes, context);
        Console.WriteLine($"基本: 往復 {Same(sales, back)}  MemoryPack {MemoryPackSerializer.Serialize(sales).Length} B / 文脈なし {ContextCoder.Encode(sales, new ListContext<Sale, SalePlain>()).Length} B / 文脈あり {bytes.Length} B");

        // 検査
        ContextCoder.Verify(sales, context);
        try { ContextCoder.Verify(OrderData.Make(20), new ListContext<Order, WrongContext>()); Console.WriteLine("検査: 見逃し"); } catch (InvalidOperationException e) { Console.WriteLine($"検査: {e.Message}"); }

        // 書込み先を指定
        var output = new ArrayBufferWriter<byte>();
        ContextCoder.Encode(ref output, sales, context);
        Console.WriteLine($"書込み先を指定: 同じバイト列 {output.WrittenSpan.SequenceEqual(bytes)}");

        // MemoryPack / ApexPack
        var report = new Report { Title = "12月", Sales = sales, Checksum = 7 };
        byte[] mp = MemoryPackSerializer.Serialize(report), ap = ApexPack.Serializer.Serialize(report);
        var m = MemoryPackSerializer.Deserialize<Report>(mp)!; var a = ApexPack.Serializer.Deserialize<Report>(ap);
        Console.WriteLine($"MemoryPack {mp.Length} B 往復 {Same(sales, m.Sales) && m.Checksum == 7} / ApexPack {ap.Length} B 往復 {Same(sales, a.Sales) && a.Checksum == 7}");

        // Stream
        using var stream = new MemoryStream();
        using (var writer = new ContextStreamWriter<Sale>(stream, new SaleContext()))
        {
            foreach (Sale[] block in sales.Chunk(256)) writer.WriteBlock(block);
        }
        stream.Position = 0;
        var reader = new ContextStreamReader<Sale>(stream, new SaleContext());
        var all = new List<Sale>();
        while (reader.ReadBlock(all)) { }
        Console.WriteLine($"Stream {stream.Length} B 往復 {Same(sales, all)}");

        // 事前学習: 見本で覚えさせてから固定する
        var trained = new ListContext<Sale, SaleContext>();
        ContextCoder.Encode(MakeSales(5000), trained);
        trained.Freeze();
        var small = sales.GetRange(0, 3);
        Console.WriteLine($"3件だけ: MemoryPack {MemoryPackSerializer.Serialize(small).Length} B / 学習なし {ContextCoder.Encode(small, context).Length} B / 事前学習 {ContextCoder.Encode(small, trained).Length} B 往復 {Same(small, ContextCoder.Decode(ContextCoder.Encode(small, trained), trained))}");
    }
}
