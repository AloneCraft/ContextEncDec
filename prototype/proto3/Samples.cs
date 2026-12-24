using System.Buffers;
using System.IO.Pipelines;
using ApexPack;
using ContextEncDec;
using MemoryPack;

namespace Demo;

public enum Country : byte { JP, US, DE }
public enum Currency : byte { JPY, USD, EUR }

[MemoryPackable, Packable]
public partial record Sale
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

    public SalePlain() { _id = Integer(); _country = Symbols(3); _currency = Symbols(3); _item = Text(); _price = Integer(); }

    public override Sale Code<TCoder>(ref TCoder c, Sale v)
    {
        int id       = (int)_id.Code(ref c, (ulong)v.Id);
        var country  = (Country)_country.Code(ref c, (int)v.Country);
        var currency = (Currency)_currency.Code(ref c, (int)v.Currency);
        string item  = _item.Code(ref c, v.Item);
        int price    = (int)_price.Code(ref c, (ulong)v.Price);
        return TCoder.IsDecoding ? new Sale { Id = id, Country = country, Currency = currency, Item = item, Price = price } : v;
    }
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

[MemoryPackable, Packable]
public partial class Report
{
    public string Title { get; set; } = "";
    [ContextPack<List<Sale>, ListContext<Sale, SaleContext>>]
    [Formatter(typeof(ApexContextFormatter<List<Sale>, ListContext<Sale, SaleContext>>))]
    public List<Sale>? Sales { get; set; }
    public int Checksum { get; set; }
}

// 事前学習を組み込みでも使う
public sealed class SalesContext : ListContext<Sale, SaleContext>
{
    public static byte[] Learned = [];              // 実際には、アプリに埋め込んだファイルを読む
    protected override ReadOnlySpan<byte> Prior => Learned;
}
[MemoryPackable, Packable]
public partial class SmallReport
{
    [ContextPack<List<Sale>, SalesContext>]
    [Formatter(typeof(ApexContextFormatter<List<Sale>, SalesContext>))]
    public List<Sale>? Sales { get; set; }
}

// 計画を変えたとき: 番号を増やし、古いモデルを残す
public sealed class SaleContext2 : ContextModel<Sale>
{
    private readonly IntModel _id, _price; private readonly SymbolModel _country, _currency; private readonly TextModel _item; private readonly Kept<int> _prevId;
    public SaleContext2() { _id = Integer(); _country = Symbols(3); _currency = Symbols(3, contexts: 3); _item = Text(); _price = Integer(contexts: 3); _prevId = Keep(0); }
    public override byte Plan => 2;
    public override ContextModel<Sale>? ForPlan(byte plan) => plan == 1 ? new SaleContext() : null;
    public override Sale Code<TCoder>(ref TCoder c, Sale v)
    {
        int id = _prevId.Value + (int)_id.CodeSigned(ref c, v.Id - _prevId.Value); var country = (Country)_country.Code(ref c, (int)v.Country); var currency = (Currency)_currency.Code(ref c, (int)v.Currency, (int)country);
        string item = _item.Code(ref c, v.Item); int price = (int)_price.Code(ref c, (ulong)v.Price, (int)country); _prevId.Value = id;
        return TCoder.IsDecoding ? new Sale { Id = id, Country = country, Currency = currency, Item = item, Price = price } : v;
    }
}
[MemoryPackable, Packable] public partial class Report2 { public string Title { get; set; } = ""; [ContextPack<List<Sale>, ListContext<Sale, SaleContext2>>] [Formatter(typeof(ApexContextFormatter<List<Sale>, ListContext<Sale, SaleContext2>>))] public List<Sale>? Sales { get; set; } public int Checksum { get; set; } }

public static class Samples
{
    public static List<Sale> MakeSales(int n, int seed = 1, int firstId = 1000)
    {
        string[] items = ["りんご", "バナナ", "さくらんぼ", "ぶどう", "メロン"]; int[] prices = [120, 80, 600, 450, 2800]; var r = new Random(seed); var l = new List<Sale>(); var country = Country.JP;
        for (int i = 0; i < n; i++) { if (r.Next(5) == 0) country = (Country)r.Next(3); int k = r.Next(items.Length); if (r.Next(20) == 0) prices[k] += r.Next(-5, 6); l.Add(new Sale { Id = firstId + i, Country = country, Currency = (Currency)country, Item = items[k], Price = prices[k] }); }
        return l;
    }

    public static async Task Run()
    {
        var sales = MakeSales(1000);
        var context = new ListContext<Sale, SaleContext>();
        byte[] bytes = ContextCoder.Encode(sales, context);
        List<Sale> back = ContextCoder.Decode(bytes, context);
        Console.WriteLine($"基本: 往復 {sales.SequenceEqual(back)}  MemoryPack {MemoryPackSerializer.Serialize(sales).Length} B / 文脈なし {ContextCoder.Encode(sales, new ListContext<Sale, SalePlain>()).Length} B / 文脈あり {bytes.Length} B / 測定だけ {ContextCoder.Measure(sales, context) / 8:F1} B");
        ContextCoder.Verify(sales, context, (a, b) => a.SequenceEqual(b));

        var output = new ArrayBufferWriter<byte>();
        ContextCoder.Encode(ref output, sales, context);
        Console.WriteLine($"書込み先を指定: 同じバイト列 {output.WrittenSpan.SequenceEqual(bytes)}");
        var pipe = new Pipe(); PipeWriter pw = pipe.Writer; ContextCoder.Encode(ref pw, sales, context); await pw.FlushAsync(); await pw.CompleteAsync(); var got = await pipe.Reader.ReadAsync(); Console.WriteLine($"Pipe: 同じバイト列 {got.Buffer.ToArray().AsSpan().SequenceEqual(bytes)}");

        var report = new Report { Title = "12月", Sales = sales, Checksum = 7 };
        byte[] mp = MemoryPackSerializer.Serialize(report), ap = ApexPack.Serializer.Serialize(report);
        var m = MemoryPackSerializer.Deserialize<Report>(mp)!; var x = ApexPack.Serializer.Deserialize<Report>(ap);
        Console.WriteLine($"MemoryPack {mp.Length} B 往復 {sales.SequenceEqual(m.Sales!) && m.Checksum == 7} / ApexPack {ap.Length} B 往復 {sales.SequenceEqual(x.Sales!) && x.Checksum == 7}");
        var m2 = MemoryPackSerializer.Deserialize<Report2>(mp)!; var x2 = ApexPack.Serializer.Deserialize<Report2>(ap); string refused = ""; try { MemoryPackSerializer.Deserialize<Report>(MemoryPackSerializer.Serialize(new Report2 { Sales = sales })); } catch (InvalidDataException e) { refused = e.Message; }
        Console.WriteLine($"計画1のデータを計画2の型で読む: {sales.SequenceEqual(m2.Sales!) && m2.Checksum == 7} {sales.SequenceEqual(x2.Sales!) && x2.Checksum == 7} / 知らない計画: {refused}");

        foreach (int size in new[] { 1000, 256, 64, 16, 1 })
        {
            using var stream = new MemoryStream();
            using (var writer = new ContextStreamWriter<Sale>(stream, new SaleContext()))
            {
                foreach (Sale[] block in sales.Chunk(size)) writer.WriteBlock(block);
                writer.Complete();
            }
            stream.Position = 0;
            var reader = new ContextStreamReader<Sale>(stream, new SaleContext());
            var all = new List<Sale>();
            while (reader.ReadBlock(all)) { }
            stream.Position = 0; var old = new ContextStreamReader<Sale>(stream, new SaleContext2()); var all2 = new List<Sale>(); while (old.ReadBlock(all2)) { }
            Console.WriteLine($"Stream {size,4} 件ごと {stream.Length} B 往復 {sales.SequenceEqual(all)} 計画2で読む {sales.SequenceEqual(all2)}");
        }

        // 事前学習
        var messages = MakeSales(6000, seed: 2).Chunk(3).Select(q => q.ToList()).ToList();
        var learner = new ListContext<Sale, SaleContext>();
        byte[] prior = ContextCoder.Train(messages, learner);
        SalesContext.Learned = prior; var trained = new SalesContext();
        double a0 = 0, a1 = 0, a2 = 0; int count = 0;
        for (int s = 10; s < 210; s++) { var small = MakeSales(3, s, 1000 + s * 7); var e = ContextCoder.Encode(small, trained); if (!small.SequenceEqual(ContextCoder.Decode(e, trained)) || !e.AsSpan().SequenceEqual(ContextCoder.Encode(small, learner))) throw new Exception("prior"); a0 += MemoryPackSerializer.Serialize(small).Length; a1 += ContextCoder.Encode(small, context).Length; a2 += e.Length; count++; }
        var one = new SmallReport { Sales = MakeSales(3, 10) }; byte[] om = MemoryPackSerializer.Serialize(one), oa = ApexPack.Serializer.Serialize(one);
        Console.WriteLine($"3件だけ(200通りの平均): MemoryPack {a0 / count:F1} B / 学習なし {a1 / count:F1} B / 事前学習 {a2 / count:F1} B(学習結果 {prior.Length} B)");
        Console.WriteLine($"組込みでも事前学習: MemoryPack {om.Length} B {one.Sales.SequenceEqual(MemoryPackSerializer.Deserialize<SmallReport>(om)!.Sales!)} / ApexPack {oa.Length} B {one.Sales.SequenceEqual(ApexPack.Serializer.Deserialize<SmallReport>(oa).Sales!)}");
    }
}
