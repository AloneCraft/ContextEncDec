using ApexPack;
using ContextEncDec.Probe;
using MemoryPack;

namespace ContextEncDec.Hosts.Probe;

/// <summary>一覧のメンバーだけを縮める型。前後に、ふつうのメンバーがある。</summary>
[MemoryPackable, Packable]
public partial class Report
{
    public string Title { get; set; } = "";

    [ContextPack<List<Sale>, ListContext<Sale, SaleContext>>]
    [Formatter(typeof(ApexContextFormatter<List<Sale>, ListContext<Sale, SaleContext>>))]
    public List<Sale>? Sales { get; set; }

    public int Checksum { get; set; }
}

/// <summary>事前学習を足した 2 番目の計画。</summary>
[MemoryPackable, Packable]
public partial class Report2
{
    public string Title { get; set; } = "";

    [ContextPack<List<Sale>, SalesContext2>]
    [Formatter(typeof(ApexContextFormatter<List<Sale>, SalesContext2>))]
    public List<Sale>? Sales { get; set; }

    public int Checksum { get; set; }
}

/// <summary>学習し直した 3 番目の計画。</summary>
[MemoryPackable, Packable]
public partial class Report3
{
    public string Title { get; set; } = "";

    [ContextPack<List<Sale>, SalesContext3>]
    [Formatter(typeof(ApexContextFormatter<List<Sale>, SalesContext3>))]
    public List<Sale>? Sales { get; set; }

    public int Checksum { get; set; }
}

public sealed class SalesContext2 : ListContext<Sale, SaleContext>
{
    private static readonly byte[] s_learned = Priors.Read("sales2.ctxprior");
    protected override ReadOnlySpan<byte> Prior => s_learned;
    public override byte Plan => 2;
    public override ContextModel<List<Sale>>? ForPlan(byte plan) => plan == 1 ? new ListContext<Sale, SaleContext>() : null;
}

public sealed class SalesContext3 : ListContext<Sale, SaleContext>
{
    private static readonly byte[] s_learned = Priors.Read("sales3.ctxprior");
    protected override ReadOnlySpan<byte> Prior => s_learned;
    public override byte Plan => 3;
    public override ContextModel<List<Sale>>? ForPlan(byte plan) => plan switch { 1 => new ListContext<Sale, SaleContext>(), 2 => new SalesContext2(), _ => null };
}

/// <summary>
/// 固定した事前学習のファイル。Train の結果はライブラリの版で変わり得るので、作り直さずに、この中身を使い続ける。
/// </summary>
public static class Priors
{
    public static byte[] Read(string name)
    {
        using var stream = typeof(Priors).Assembly.GetManifestResourceStream(name) ?? throw new FileNotFoundException(name);
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>見本から作る。初めて置くときだけ使う。</summary>
    public static void Write(string folder)
    {
        foreach (var (name, seed, confidence) in new[] { ("sales2.ctxprior", 1UL, 3), ("sales3.ctxprior", 40UL, 5) })
        {
            var messages = Samples.Sales(600, seed).Chunk(3).Select(c => c.ToList()).ToList();
            File.WriteAllBytes(Path.Combine(folder, name), ContextCoder.Train(messages, new ListContext<Sale, SaleContext>(), confidence));
        }
    }
}
