namespace ContextEncDec.Tests;

/// <summary>公開する型の一覧。メンバーまで含めた 9 章との照合は、ContextEncDec.Hosts.Tests の ApiTests で行う。</summary>
public class ApiTests
{
    [Fact]
    public void 公開する型()
    {
        string[] expected =
        [
            "BitModel", "Cdf16", "ContextCoder", "ContextLimits", "ContextModel", "ContextModel`1", "CountTable", "FlagModel", "IContextCoder", "IWordSink", "IntModel",
            "ContextStreamReader`1", "ContextStreamWriter`1", "CountModel", "IContextEncDec`1", "IContextKeys", "IKeyNumbers`1", "KeyNumbersExtensions", "KeyNumbers`1", "KeyRange", "KeptMap`2", "Kept`1", "ListContext`1", "ListContext`2", "NumberModel", "NumberStyle", "RangeDecoder", "RangeEncoder`1", "ReferenceModel`1", "SortedTextModel", "SymbolModel", "TextModel",
        ];
        Assert.Equal(expected.Order(StringComparer.Ordinal), typeof(ContextModel).Assembly.GetExportedTypes().Select(t => t.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["Runs", "Frequent", "Even", "Ascending", "Follow"], Enum.GetNames<NumberStyle>());
    }
}
