using ContextEncDec;

namespace ContextEncDec.Probe;

/// <summary>同じ書込みを繰り返し、2 回目からの 1 回ごとに確保した量を調べる。</summary>
public sealed class AllocationMeter
{
    private const int Times = 50;

    private readonly List<string> _found = [];
    private int _writes;

    /// <summary>「名前 何回目 確保した量」を、確保があった回だけ返す。最後に、調べた回数を返す。</summary>
    public IEnumerable<string> Lines => [.. _found, $"writes {_writes}"];

    public void Measure(string name, Action write)
    {
        // GC が起きると、実行環境がジェネリックな仮想メソッドの呼出し先の控えを捨て、次の呼出しで作り直す。
        // その数キロバイトが混じらないように、GC の起きない区間で調べる。区間に入るときの GC の後に、1 回書いておく。
        if (!GC.TryStartNoGCRegion(8 << 20)) throw new InvalidOperationException("GC を止められません。");
        write();
        for (int i = 2; i <= Times; i++, _writes++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            write();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            if (allocated != 0) _found.Add($"{name} {i} {allocated}");
        }
        GC.EndNoGCRegion();                 // 途中で GC が起きていたら、ここで例外になる
    }
}

/// <summary>このライブラリだけを使う書込みの、2 回目からの確保。</summary>
public static class Allocations
{
    public static IEnumerable<string> Lines()
    {
        var meter = new AllocationMeter();
        void Run<T>(string name, T value, ContextModel<T> model)
        {
            var buffer = new byte[1 << 20];
            meter.Measure(name, () => Write(value, model, buffer));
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
        int[] numbers = [.. Enumerable.Range(0, 100)];
        Run("references-text", numbers.Select(i => $"k{i}").ToArray(), new ReferencesContext<string>());
        Run("references-number", numbers, new ReferencesContext<int>());
        Run("references-pair", numbers.Select(i => ($"k{i}", i)).ToArray(), new ReferencesContext<(string, int)>());
        // Stream。書込み器を作るときと、1 塊目の分は数えない。
        foreach (bool independent in new[] { false, true })
        {
            var target = new MemoryStream(new byte[4 << 20]);
            var writer = new ContextStreamWriter<Sale>(target, new SaleContext(), independent);
            var block = Samples.Sales(500).ToArray();
            meter.Measure(independent ? "stream-independent" : "stream", () => writer.WriteBlock(block));
            writer.Complete();
        }
        // 学習のすぐ後のモデルと、学習に使った 1 通。
        var trained = new ListContext<Sale, SaleContext>();
        ContextCoder.Train([.. Samples.Sales(600).Chunk(3).Select(c => c.ToList())], trained);
        Run("trained", Samples.Sales(500), trained);
        return meter.Lines;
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

/// <summary>キーを番号表へ足してから、同じキーを、参照の 3 通りの書き方で書く。</summary>
public sealed class ReferencesContext<TKey> : ContextModel<TKey[]> where TKey : notnull
{
    private readonly KeyNumbers<TKey> _keys;
    private readonly ReferenceModel<TKey> _reference;
    public ReferencesContext() { _keys = Keys<TKey>(); _reference = Reference(_keys); }
    public override TKey[] Code<TC>(ref TC c, TKey[] v)
    {
        foreach (var key in v) _keys.Add(ref c, key);
        foreach (var key in v)
        {
            _reference.Code(ref c, key);
            _reference.Code(ref c, key, new KeyRange(0, v.Length));
            _reference.CodeOrNull(ref c, key);
        }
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
