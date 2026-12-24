using System.Text.Json;
using ContextEncDec.Probe;

namespace ContextEncDec.Tests;

/// <summary>固定した見本が、いつまでも、どの環境でも同じように読み書きできること(仕様書 6.5、12 章)。</summary>
public class GoldenTests
{
    private static string PathOf(string name) => Path.Combine(AppContext.BaseDirectory, "Golden", name);

    private static void CheckFile<TFile, T>(string valueName, string name, Func<TFile, T> toValue, Func<TFile, ContextModel<T>> model, Func<T, T, bool> same)
    {
        var file = JsonSerializer.Deserialize<TFile>(File.ReadAllText(PathOf(valueName + ".json")))!;
        byte[] bytes = File.ReadAllBytes(PathOf(name + ".bin"));
        Assert.True(same(toValue(file), ContextCoder.Decode(bytes, model(file))), name + " を読むと違う値になる");
        Assert.Equal(bytes, ContextCoder.Encode(toValue(file), model(file)));
    }

    [Fact]
    public void 保存した見本を読める()
    {
        CheckFile<List<Sale>, List<Sale>>("sales", "sales", f => f, _ => new ListContext<Sale, SaleContext>(), (a, b) => a.Count == 200 && a.SequenceEqual(b));
        foreach (bool repeats in new[] { false, true })
            CheckFile<int[]?[], List<string?>>("words", repeats ? "words-repeats" : "words", f => [.. f.Select(Golden.FromUnits)], _ => new ListContext<string?>(new WordContext(repeats)), (a, b) => a.Count == 300 && a.SequenceEqual(b));
        foreach (var style in Enum.GetValues<NumberStyle>())
            CheckFile<Golden.NumberFile, (int Count, int[] Values)>($"number-{style}", $"number-{style}", f => (f.Count, f.Values), f => new NumbersContext(f.Style), (a, b) => a.Count == b.Count && a.Values.Length == 300 && a.Values.SequenceEqual(b.Values));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("DOTNET_EnableAVX2")]
    [InlineData("DOTNET_EnableHWIntrinsic")]
    [InlineData("DOTNET_TieredCompilation")]
    public async Task 環境を変えても同じ結果になる(string? turnOff)
    {
        string[] lines = await ProbeProcess.Run(turnOff);
        Assert.StartsWith($"# {Environment.Version} ", lines[0]);
        if (turnOff is "DOTNET_EnableAVX2" or "DOTNET_EnableHWIntrinsic") Assert.Contains("Avx2=False", lines[0]);
        if (turnOff is "DOTNET_EnableHWIntrinsic") Assert.Contains("Vector128=False", lines[0]);
        Assert.Equal(File.ReadAllLines(PathOf("results.txt")), lines[1..]);
    }
}
