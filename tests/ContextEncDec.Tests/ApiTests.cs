namespace ContextEncDec.Tests;

/// <summary>公開する型が、仕様書 9 章のうち段階 1 の分だけであること。</summary>
public class ApiTests
{
    [Fact]
    public void 公開する型()
    {
        string[] expected =
        [
            "BitModel", "Cdf16", "ContextCoder", "ContextLimits", "ContextModel", "ContextModel`1", "CountTable", "FlagModel", "IContextCoder", "IWordSink", "IntModel",
            "KeptMap`2", "Kept`1", "ListContext`1", "ListContext`2", "NumberModel", "NumberStyle", "RangeDecoder", "RangeEncoder`1", "SymbolModel", "TextModel",
        ];
        Assert.Equal(expected.Order(StringComparer.Ordinal), typeof(ContextModel).Assembly.GetExportedTypes().Select(t => t.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["Runs", "Frequent", "Even", "Ascending"], Enum.GetNames<NumberStyle>());
    }
}
