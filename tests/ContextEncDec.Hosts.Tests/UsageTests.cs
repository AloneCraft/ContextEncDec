using System.Text.Json;
using System.Text.RegularExpressions;
using ContextEncDec.Hosts.Tests.Usage;
using MemoryPack;

namespace ContextEncDec.Hosts.Tests;

/// <summary>使い方の 3〜5 章のコードが、文書のとおりにビルドでき、書いたとおりに動くこと。</summary>
public class UsageTests
{
    private static List<Sale> Sales(int count, int seed = 1)
    {
        var dice = new Random(seed);
        string[] items = ["りんご", "みかん", "ぶどう", "もも"];
        int[] prices = [120, 80, 300, 250];
        return [.. Enumerable.Range(0, count).Select(i =>
        {
            int item = dice.Next(4), country = dice.Next(3);
            return new Sale { Id = 1000 + i, Country = (Country)country, Currency = (Currency)country, Item = items[item], Price = prices[item] + dice.Next(3) };
        })];
    }

    [Fact]
    public void 文書のコードはすべてビルドした試験の中にある()
    {
        string document = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Usage.md"));
        document = document[document.IndexOf("\n## 3. ", StringComparison.Ordinal)..document.IndexOf("\n## 6. ", StringComparison.Ordinal)];
        string built = string.Concat(Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Usage"), "*.cs").Append(Path.Combine(AppContext.BaseDirectory, "UsageTests.cs")).Select(File.ReadAllText));
        string squeezed = Squeeze(built);
        var blocks = Regex.Matches(document, "```csharp\\r?\\n(.*?)```", RegexOptions.Singleline);
        Assert.Equal(27, blocks.Count);
        foreach (Match block in blocks)
        {
            // 「// …」は省略の印なので、前後を別々に探す。「// using …;」は、実際の using として書いてある。
            foreach (string part in Regex.Split(block.Groups[1].Value, @"^\s*// …\r?\n", RegexOptions.Multiline))
            {
                string code = Regex.Replace(part, @"^// (using [\w.]+;)\r?\n", m => { Assert.Contains(m.Groups[1].Value, built); return ""; }, RegexOptions.Multiline);
                code = code.Replace("using ContextEncDec;", "");
                Assert.True(squeezed.Contains(Squeeze(code), StringComparison.Ordinal), "試験の中にない: " + code);
            }
        }

        static string Squeeze(string code) => Regex.Replace(code, @"\s+", "");
    }

    [Fact]
    public void 三章のコードが動く()
    {
        var sales = Sales(200);
        var context = new ListContext<Sale, SaleContext>();
        byte[] bytes = ContextCoder.Encode(sales, context);
        List<Sale> back = ContextCoder.Decode(bytes, context);
        Assert.Equal(sales, back);
        Assert.InRange(bytes.Length, 1, MemoryPackSerializer.Serialize(sales.Select(s => s.Item).ToArray()).Length);
        ContextCoder.Verify(sales, context, (a, b) => a.SequenceEqual(b));
        ContextCoder.Verify(sales, context, (a, b) => JsonSerializer.Serialize(a) == JsonSerializer.Serialize(b));
        double bits = ContextCoder.Measure(sales, context);   // 書いたときの大きさ(ビット)
        Assert.InRange(bytes.Length * 8 - bits, 0, 32);

        // 文脈に v を使った書き間違いは、文書のとおりの文で知らされる。
        var wrong = Assert.ThrowsAny<Exception>(() => ContextCoder.Verify(sales, new ListContext<Sale, WrongContext>(), (a, b) => a.SequenceEqual(b)));
        Assert.Matches(@"^符号化と復号で、\d+ 回目に使う表が違います。文脈は Code が返した値だけで決めてください。", wrong.Message);
    }

    private sealed class WrongContext : ContextModel<Sale>
    {
        private readonly SymbolModel _country, _currency;
        public WrongContext() { _country = Symbols(3); _currency = Symbols(3, contexts: 3); }
        public override Sale Code<TCoder>(ref TCoder c, Sale v)
        {
            var country = (Country)_country.Code(ref c, (int)v.Country);
            var currency = (Currency)_currency.Code(ref c, (int)v.Currency, context: (int)v.Country);
            return TCoder.IsDecoding ? new Sale { Country = country, Currency = currency } : v;
        }
    }

    [Fact]
    public void 三章の場面別の書き方が動く()
    {
        var orders = Enumerable.Range(0, 80).Select(i => new Order
        {
            Kind = (Kind)(i % 3), Amount = i * i * 31, Discount = i % 4 == 1 ? i * 10 : null, Country = (Country)(i / 7 % 3),
            Samples = [.. Enumerable.Range(0, i % 6).Select(k => i * 100 - k * 3)], To = new Address(i % 2 == 0 ? "東京" : "大阪", 100_0001 + i), Path = $"/data/2026/12/{i % 5}/report.csv",
        }).ToList();
        ContextCoder.Verify(orders, new ListContext<Order, OrderContext>(), (a, b) => JsonSerializer.Serialize(a) == JsonSerializer.Serialize(b));
        var tree = new Node { Value = 1, Children = [new Node { Value = -5 }, new Node { Value = 7, Children = [new Node { Value = 9 }] }] };
        ContextCoder.Verify(tree, new NodeContext(), (a, b) => JsonSerializer.Serialize(a) == JsonSerializer.Serialize(b));
    }

    [Fact]
    public void 三章の書き方の変更が動く()
    {
        // 番号 1 と 2 で書いた Stream を、番号 3 のモデルで読む。
        var sales = Sales(30);
        foreach (ContextModel<Sale> model in new ContextModel<Sale>[] { new SaleContext(), new SaleContext2(), new SaleContext3() })
        {
            var stream = new MemoryStream();
            var writer = new ContextStreamWriter<Sale>(stream, model);
            writer.WriteBlock(sales.ToArray());
            writer.Complete();
            stream.Position = 0;
            List<Sale> back = [];
            var reader = new ContextStreamReader<Sale>(stream, new SaleContext3());
            while (reader.ReadBlock(back)) { }
            Assert.Equal(sales, back);
        }
    }

    [Fact]
    public void 四章のコードが動く()
    {
        var sales = Sales(1000);
        var (bytes, back) = Usage.ForMemoryPack.Example.Run(new() { Title = "題", Sales = sales, Checksum = 5 });
        Assert.Equal(("題", 5), (back!.Title, back.Checksum));
        Assert.Equal(sales, back.Sales);
        Assert.InRange(bytes.Length, 1, sales.Count * 4);
        var (_, second) = Usage.ForApexPack.Example.Run(new() { Title = "題", Sales = sales, Checksum = 5 });
        Assert.Equal(("題", 5), (second.Title, second.Checksum));
        Assert.Equal(sales, second.Sales);
        Assert.Equal(sales, Streams.Run(new MemoryStream(), sales));
    }

    [Fact]
    public void 五章のコードが動く()
    {
        var messages = Sales(1500).Chunk(3).Select(c => c.ToList()).ToList();
        var three = Sales(3, seed: 9);
        var (learned, bytes) = Training.Learn(messages, three);
        Assert.True(bytes.Length < ContextCoder.Encode(three, new ListContext<Sale, SaleContext>()).Length);
        Assert.Equal(three, ContextCoder.Decode(bytes, Training.Load(learned)));

        var stream = new MemoryStream();
        using (var writer = Training.Open(stream, learned)) { writer.WriteBlock(three.ToArray()); writer.Complete(); }
        stream.Position = 0;
        var item = new SaleContext();
        new ListContext<Sale>(item).LoadPrior(learned);
        List<Sale> back = [];
        Assert.True(new ContextStreamReader<Sale>(stream, item).ReadBlock(back));
        Assert.Equal(three, back);

        // 文書のクラスは、今いるフォルダーのファイルを読む。型を最初に使うときに読まれるので、先に置いておく。
        string before = Environment.CurrentDirectory, folder = Directory.CreateTempSubdirectory("ctx").FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(folder, "Sale.ctxprior"), learned);
            File.WriteAllBytes(Path.Combine(folder, "Sale.v3.ctxprior"), ContextCoder.Train(messages, new ListContext<Sale, SaleContext>(), confidence: 9));
            Environment.CurrentDirectory = folder;
            var report = new SmallReport { Sales = three };
            Assert.Equal(three, MemoryPackSerializer.Deserialize<SmallReport>(MemoryPackSerializer.Serialize(report))!.Sales);
            Assert.Equal(three, ApexPack.Serializer.Deserialize<SmallReport>(ApexPack.Serializer.Serialize(report)).Sales);
            Assert.Equal(bytes, ContextCoder.Encode(three, new SalesContext()));
            Assert.Equal(three, ContextCoder.Decode(ContextCoder.Encode(three, new SalesContext3()), new SalesContext3()));
            Assert.Equal(three, ContextCoder.Decode(bytes, new SalesContext3().ForPlan(2)!));
        }
        finally
        {
            Environment.CurrentDirectory = before;
            Directory.Delete(folder, recursive: true);
        }
    }
}
