using ContextEncDec;

namespace ContextEncDec.Probe;

/// <summary>2 回目からの書込みで確保した量を、1 回ごとに調べる。</summary>
public static class Allocations
{
    private const int Times = 50;

    /// <summary>「名前 何回目 確保した量」を、確保があった回だけ返す。最後に、調べた回数を返す。</summary>
    public static IEnumerable<string> Lines()
    {
        List<string> found = [];
        int writes = 0;
        void Run<T>(string name, T value, ContextModel<T> model)
        {
            var buffer = new byte[1 << 20];
            // GC が起きると、実行環境がジェネリックな仮想メソッドの呼出し先の控えを捨て、次の呼出しで作り直す。
            // その数キロバイトが混じらないように、GC の起きない区間で調べる。区間に入るときの GC の後に、1 回書いておく。
            if (!GC.TryStartNoGCRegion(8 << 20)) throw new InvalidOperationException("GC を止められません。");
            Write(value, model, buffer);
            for (int i = 2; i <= Times; i++, writes++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                Write(value, model, buffer);
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                if (allocated != 0) found.Add($"{name} {i} {allocated}");
            }
            GC.EndNoGCRegion();             // 途中で GC が起きていたら、ここで例外になる
        }
        Run("sales", Samples.Sales(500), new ListContext<Sale, SaleContext>());
        Run("words", Samples.Words(500), new ListContext<string?>(new WordContext(false)));
        Run("words-repeats", Samples.Words(500), new ListContext<string?>(new WordContext(true)));
        Run("chain", Node.Chain(65), new NodeContext());
        foreach (var style in Enum.GetValues<NumberStyle>()) Run($"number-{style}", Samples.Numbers(style, 70_000, 500), new NumbersContext(style));
        return [.. found, $"writes {writes}"];
    }

    private static void Write<T>(T value, ContextModel<T> model, byte[] buffer)
    {
        model.Reset();
        var e = new RangeEncoder<ArraySink>(new ArraySink(buffer), model.Limits);
        model.Code(ref e, value);
        e.Finish();
    }
}

/// <summary>決まった大きさの配列へ書く。追加の確保をしない書込み先として、公開された入口だけで作る。</summary>
public struct ArraySink(byte[] target) : IWordSink
{
    public int Length;
    public void WriteWord(uint word) { for (int i = 24; i >= 0; i -= 8) target[Length++] = (byte)(word >> i); }
    public void WriteTail(ulong topBytes, int count) { for (int i = 0; i < count; i++) target[Length++] = (byte)(topBytes >> 56 - 8 * i); }
}
