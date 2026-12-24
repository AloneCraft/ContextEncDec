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
            Measure(name, () => Write(value, model, buffer));
        }
        void Measure(string name, Action write)
        {
            // GC が起きると、実行環境がジェネリックな仮想メソッドの呼出し先の控えを捨て、次の呼出しで作り直す。
            // その数キロバイトが混じらないように、GC の起きない区間で調べる。区間に入るときの GC の後に、1 回書いておく。
            if (!GC.TryStartNoGCRegion(8 << 20)) throw new InvalidOperationException("GC を止められません。");
            write();
            for (int i = 2; i <= Times; i++, writes++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                write();
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                if (allocated != 0) found.Add($"{name} {i} {allocated}");
            }
            GC.EndNoGCRegion();             // 途中で GC が起きていたら、ここで例外になる
        }
        Run("sales", Samples.Sales(500), new ListContext<Sale, SaleContext>());
        Run("words", Samples.Words(500), new ListContext<string?>(new WordContext(false)));
        Run("words-repeats", Samples.Words(500), new ListContext<string?>(new WordContext(true)));
        Run("chain", Node.Chain(65), new NodeContext());
        foreach (var style in Enum.GetValues<NumberStyle>()) Run($"number-{style}", Samples.Numbers(style, Samples.LargeCount(style), 500), new NumbersContext(style));
        Run("within", WithinContext.Sample(), new WithinContext());
        var customers = new CustomerContext();
        Run("customers", Shop.Make(60, 1).Customers, new ListContext<Customer>(customers));
        Run("places", Shop.Make(60, 1).Places, new ListContext<ShipTo>(new ShipToContext(customers.Ids)));
        Run("counts", new int[] { 5, 1, 3, 1, 9 }, new TallyContext());
        // Stream。書込み器を作るときと、1 塊目の分は数えない。
        foreach (bool independent in new[] { false, true })
        {
            var target = new MemoryStream(new byte[4 << 20]);
            var writer = new ContextStreamWriter<Sale>(target, new SaleContext(), independent);
            var block = Samples.Sales(500).ToArray();
            Measure(independent ? "stream-independent" : "stream", () => writer.WriteBlock(block));
            writer.Complete();
        }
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

/// <summary>回数の表と、それを使い切る番号を書く。</summary>
public sealed class TallyContext : ContextModel<int[]>
{
    private readonly CountModel _numbers;
    public TallyContext() => _numbers = Counts();
    public override int[] Code<TC>(ref TC c, int[] v)
    {
        _numbers.Begin(ref c, v, v.Length);
        for (int i = 0; i < v.Length; i++) for (int k = 0; k < v[i]; k++) _numbers.Code(ref c, i);
        return v;
    }
}

/// <summary>決まった大きさの配列へ書く。追加の確保をしない書込み先として、公開された入口だけで作る。</summary>
public struct ArraySink(byte[] target) : IWordSink
{
    public int Length;
    public void WriteWord(uint word) { for (int i = 24; i >= 0; i -= 8) target[Length++] = (byte)(word >> i); }
    public void WriteTail(ulong topBytes, int count) { for (int i = 0; i < count; i++) target[Length++] = (byte)(topBytes >> 56 - 8 * i); }
}
