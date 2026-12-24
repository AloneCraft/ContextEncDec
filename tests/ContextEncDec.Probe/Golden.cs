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
            var numbers = Samples.Numbers(style, 70_000, 300);
            Save(folder, $"number-{style}", new NumberFile(style, numbers.Count, numbers.Values), numbers, new NumbersContext(style));
        }
        File.WriteAllLines(Path.Combine(folder, "results.txt"), Results.Lines());
    }

    private static void Save<TFile, T>(string folder, string name, TFile file, T value, ContextModel<T> model)
    {
        File.WriteAllText(Path.Combine(folder, name + ".json"), JsonSerializer.Serialize(file));
        File.WriteAllBytes(Path.Combine(folder, name + ".bin"), ContextCoder.Encode(value, model));
    }
}
