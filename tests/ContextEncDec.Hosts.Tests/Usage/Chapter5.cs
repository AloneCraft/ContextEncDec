// 使い方(docs/Usage.md)のコードを、そのまま写したもの。UsageTests が、文書と同じかを確かめる。
using ApexPack;
using MemoryPack;

namespace ContextEncDec.Hosts.Tests.Usage;

public sealed class SalesContext : ListContext<Sale, SaleContext>
{
    private static readonly byte[] s_learned = File.ReadAllBytes("Sale.ctxprior");   // Train の戻り値を保存したもの
    protected override ReadOnlySpan<byte> Prior => s_learned;

    public override byte Plan => 2;                                    // 学習なしの 1 と区別する
    public override ContextModel<List<Sale>>? ForPlan(byte plan)       // 学習なしで書いた古いデータを読む
        => plan == 1 ? new ListContext<Sale, SaleContext>() : null;
}

public sealed class SalesContext3 : ListContext<Sale, SaleContext>
{
    private static readonly byte[] s_learned = File.ReadAllBytes("Sale.v3.ctxprior");
    protected override ReadOnlySpan<byte> Prior => s_learned;

    public override byte Plan => 3;
    public override ContextModel<List<Sale>>? ForPlan(byte plan)
        => plan switch { 1 => new ListContext<Sale, SaleContext>(), 2 => new SalesContext(), _ => null };
}

[MemoryPackable, Packable]
public partial class SmallReport
{
    [ContextPack<List<Sale>, SalesContext>]                                // MemoryPack
    [Formatter(typeof(ApexContextFormatter<List<Sale>, SalesContext>))]    // ApexPack
    public List<Sale>? Sales { get; set; }
}

public static class Training
{
    public static (byte[] Learned, byte[] Bytes) Learn(List<List<Sale>> messages, List<Sale> threeSales)
    {
        // messages は List<List<Sale>>。本番の 1 通と同じくらいの件数に分けた見本
        var trained = new ListContext<Sale, SaleContext>();
        byte[] learned = ContextCoder.Train(messages, trained);      // 覚えさせる。結果はファイルに保存できる

        byte[] bytes = ContextCoder.Encode(threeSales, trained);
        return (learned, bytes);
    }

    public static ListContext<Sale, SaleContext> Load(byte[] learned)
    {
        var context = new ListContext<Sale, SaleContext>();
        context.LoadPrior(learned);
        return context;
    }

    public static ContextStreamWriter<Sale> Open(Stream stream, byte[] learned)
    {
        var item = new SaleContext();
        new ListContext<Sale>(item).LoadPrior(learned);              // item にも学習結果が入る
        var writer = new ContextStreamWriter<Sale>(stream, item);
        return writer;
    }
}
