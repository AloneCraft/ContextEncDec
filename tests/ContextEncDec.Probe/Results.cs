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
            foreach (int count in new[] { 1, 2, 3, 300, 65537, int.MaxValue })
                yield return ($"number-{style}-{count}", Check(Samples.Numbers(style, count, 1000), new NumbersContext(style), (a, b) => a.Count == b.Count && a.Values.SequenceEqual(b.Values)));
    }

    private static byte[] Check<T>(T value, ContextModel<T> model, Func<T, T, bool> same)
    {
        byte[] bytes = ContextCoder.Encode(value, model);
        return same(value, ContextCoder.Decode(bytes, model)) ? bytes : throw new InvalidOperationException("読み戻した値が違います。");
    }
}
