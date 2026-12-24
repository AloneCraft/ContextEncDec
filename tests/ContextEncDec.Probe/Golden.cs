using System.Text.Json;
using ContextEncDec;

namespace ContextEncDec.Probe;

/// <summary>
/// 固定した見本。値(.json)と、計画 1 で書いた結果(.bin)を組にしてリポジトリに置く。
/// 作り直してよいのは、バイト列が変わる仕様の変更をしたときだけである。
/// </summary>
public static class Golden
{
    /// <summary>JSON では表せない文字(対になっていないサロゲート)があるので、文字列は UTF-16 の番号の列で置く。</summary>
    public static int[]? ToUnits(string? s) => s?.Select(c => (int)c).ToArray();
    public static string? FromUnits(int[]? units) => units is null ? null : string.Concat(units.Select(u => (char)u));

    public sealed record NumberFile(NumberStyle Style, int Count, int[] Values);

    public static void Write(string folder)
    {
        Save(folder, "sales", Samples.Sales(200), Samples.Sales(200), new ListContext<Sale, SaleContext>());
        var words = Samples.Words(300);
        Save(folder, "words", words.Select(ToUnits), words, new ListContext<string?>(new WordContext(false)));
        File.WriteAllBytes(Path.Combine(folder, "words-repeats.bin"), ContextCoder.Encode(words, new ListContext<string?>(new WordContext(true))));
        foreach (var style in Enum.GetValues<NumberStyle>())
        {
            var numbers = Samples.Numbers(style, Samples.LargeCount(style), 300);
            Save(folder, $"number-{style}", new NumberFile(style, numbers.Count, numbers.Values), numbers, new NumbersContext(style));
        }
        string[] column = ColumnContext.Sample(300);
        Save(folder, "column", column, column, new ColumnContext(false));
        File.WriteAllBytes(Path.Combine(folder, "column-repeats.bin"), ContextCoder.Encode(column, new ColumnContext(true)));
        Save(folder, "within", WithinContext.Sample(), WithinContext.Sample(), new WithinContext());
        var shop = Shop.Make(30, 80);
        File.WriteAllText(Path.Combine(folder, "shop.json"), JsonSerializer.Serialize(shop));
        using (var stream = File.Create(Path.Combine(folder, "shop.bin"))) shop.Write(stream, 25);
        foreach (bool independent in new[] { false, true })
            File.WriteAllBytes(Path.Combine(folder, independent ? "sales-independent.bin" : "sales-stream.bin"), Results.SalesStream(Samples.Sales(200), 50, independent));
        // 学習の結果は、ライブラリの版で変わってよい。一度置いたファイルは作り直さず、いつまでも読めることを確かめる。
        string prior = Path.Combine(folder, "sales.ctxprior");
        if (!File.Exists(prior)) File.WriteAllBytes(prior, Results.Train(new()));
        var trained = new ListContext<Sale, SaleContext>();
        trained.LoadPrior(File.ReadAllBytes(prior));
        File.WriteAllBytes(Path.Combine(folder, "sales-trained.bin"), ContextCoder.Encode(Samples.Sales(200), trained));
        File.WriteAllLines(Path.Combine(folder, "results.txt"), Results.Lines());
    }

    private static void Save<TFile, T>(string folder, string name, TFile file, T value, ContextModel<T> model)
    {
        File.WriteAllText(Path.Combine(folder, name + ".json"), JsonSerializer.Serialize(file));
        File.WriteAllBytes(Path.Combine(folder, name + ".bin"), ContextCoder.Encode(value, model));
    }
}
