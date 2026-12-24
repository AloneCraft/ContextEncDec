using System.Security.Cryptography;

namespace ContextEncDec.Probe;

/// <summary>環境による違いを探すための、いろいろな部品を通る見本の結果。読み戻しも確かめる。</summary>
public static class Results
{
    public static IEnumerable<string> Lines() => All().Select(x => $"{x.Name} {x.Bytes.Length} {Convert.ToHexString(SHA256.HashData(x.Bytes))}");

    private static IEnumerable<(string Name, byte[] Bytes)> All()
    {
        yield return ("sales", Check(Samples.Sales(2000), new ListContext<Sale, SaleContext>(), (a, b) => a.SequenceEqual(b)));
        yield return ("everything", Check(Samples.Everything(500), new ListContext<Everything, EverythingContext>(), (a, b) => a.Zip(b).All(p => Everything.Same(p.First, p.Second))));
        yield return ("words", Check(Samples.Words(2000), new ListContext<string?>(new WordContext(false)), (a, b) => a.SequenceEqual(b)));
        yield return ("words-repeats", Check(Samples.Words(2000), new ListContext<string?>(new WordContext(true)), (a, b) => a.SequenceEqual(b)));
        yield return ("chain", Check(Node.Chain(65), new NodeContext(), Node.Same));
        foreach (var style in Enum.GetValues<NumberStyle>())
            foreach (int count in style == NumberStyle.Follow ? [1, 2, 3, 300, 65535, 65536] : new[] { 1, 2, 3, 300, 65537, int.MaxValue })
                yield return ($"number-{style}-{count}", Check(Samples.Numbers(style, count, 1000), new NumbersContext(style), (a, b) => a.Count == b.Count && a.Values.SequenceEqual(b.Values)));
        foreach (bool repeats in new[] { false, true })
            yield return (repeats ? "column-repeats" : "column", Check(ColumnContext.Sample(3000), new ColumnContext(repeats), (a, b) => a.SequenceEqual(b)));
        yield return ("within", Check(WithinContext.Sample(), new WithinContext(), (a, b) => a.SequenceEqual(b)));
        yield return ("shop", CheckShop(Shop.Make(100, 600)));
        yield return ("sales-independent", CheckStream(Samples.Sales(1000), 128, independent: true));
        yield return ("sales-stream", CheckStream(Samples.Sales(1000), 128, independent: false));
        var trained = new ListContext<Sale, SaleContext>();
        yield return ("sales-prior", Train(trained));
        yield return ("sales-trained", Check(Samples.Sales(1000), trained, (a, b) => a.SequenceEqual(b)));
    }

    /// <summary>売上を 3 件ずつに分けた見本で学習する。</summary>
    public static byte[] Train(ListContext<Sale, SaleContext> model) => ContextCoder.Train([.. Samples.Sales(900, seed: 5).Chunk(3).Select(c => c.ToList())], model);

    private static byte[] CheckShop(Shop shop)
    {
        var stream = new MemoryStream();
        shop.Write(stream);
        stream.Position = 0;
        return Shop.Read(stream).Same(shop) ? stream.ToArray() : throw new InvalidOperationException("読み戻した値が違います。");
    }

    public static byte[] SalesStream(List<Sale> sales, int blockSize, bool independent)
    {
        var stream = new MemoryStream();
        using var writer = new ContextStreamWriter<Sale>(stream, new SaleContext(), independent);
        foreach (var block in sales.Chunk(blockSize)) writer.WriteBlock(block);
        writer.Complete();
        return stream.ToArray();
    }

    private static byte[] CheckStream(List<Sale> sales, int blockSize, bool independent)
    {
        byte[] bytes = SalesStream(sales, blockSize, independent);
        var back = new List<Sale>();
        var reader = new ContextStreamReader<Sale>(new MemoryStream(bytes), new SaleContext());
        while (reader.ReadBlock(back)) { }
        return back.SequenceEqual(sales) ? bytes : throw new InvalidOperationException("読み戻した値が違います。");
    }

    private static byte[] Check<T>(T value, ContextModel<T> model, Func<T, T, bool> same)
    {
        byte[] bytes = ContextCoder.Encode(value, model);
        return same(value, ContextCoder.Decode(bytes, model)) ? bytes : throw new InvalidOperationException("読み戻した値が違います。");
    }
}
