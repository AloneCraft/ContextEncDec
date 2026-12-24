using System.Runtime.CompilerServices;

namespace ContextEncDec;

/// <summary>見本で数えた件数から、事前学習のファイルを作る(仕様書 7.3 節)。</summary>
internal static class Trainer
{
    public static byte[] Run<T>(IReadOnlyCollection<T> messages, ContextModel<T> model, int confidence, int minimumWordCount)
    {
        var initial = model.InitialState();
        var before = model.CurrentStart();
        try
        {
            // 1 回目は、文字列の出た回数を数える。2 回目は、選んだ文字列が初めからある状態で、記号を数える。
            model.SetStart(initial);
            model.CountWords(true);
            Write(messages, model, null);
            var withWords = model.WithFrequentWords(initial, minimumWordCount);
            model.CountWords(false);

            model.SetStart(withWords);
            var usage = new UsageCounter();
            model.SetLog(usage);
            Write(messages, model, usage);
            model.SetLog(null);

            // 自分で書いたファイルを読み込んで終える。学習した直後と、読み込んだ後の状態が必ず同じになる。
            byte[] file = PriorFile.Write(usage.Apply(withWords, confidence), initial);
            model.SetStart(PriorFile.Read(file, initial));
            model.Reset();
            return file;
        }
        catch
        {
            model.SetLog(null);
            model.CountWords(false);
            model.SetStart(before);
            throw;
        }
    }

    private static void Write<T>(IReadOnlyCollection<T> messages, ContextModel<T> model, UsageCounter? usage)
    {
        foreach (var message in messages)
        {
            model.Reset();
            var counter = new CountingCoder(model.Limits, usage);
            model.Code(ref counter, message);
        }
    }
}

/// <summary>どの表で、どの記号が何回出たかを数える。</summary>
internal sealed class UsageCounter : TableLog
{
    private const long InitialWeight = 2;       // 初期の確率を、2 回分として混ぜる

    private readonly List<(long[] Symbols, long[] Bits)> _models = [];
    private long[]? _counts;                    // 次の 1 記号を数える所
    private int _first;

    public override int NextModel(int symbolTables, int bitTables)
    {
        _models.Add((new long[symbolTables * 16L], new long[bitTables * 2L]));
        return _models.Count - 1;
    }

    public override void AddTable(int model, bool bit, int index)
    {
        _counts = bit ? _models[model].Bits : _models[model].Symbols;
        _first = index * (bit ? 2 : 16);
    }

    /// <summary>直前に引いた表に、記号が 1 回出たことを足す。モデルが持たない表なら、何もしない。</summary>
    public void Count(int symbol)
    {
        if (_counts is null) return;
        _counts[_first + symbol]++;
        _counts = null;
    }

    /// <summary>1 回でも使った表を、数えた回数から作り直す。</summary>
    public StartState Apply(StartState start, int confidence)
    {
        int model = 0;                          // SetLog と同じ順(親、子を登録順)に進む
        return Apply(start, confidence, ref model);
    }

    private StartState Apply(StartState start, int confidence, ref int model)
    {
        var (symbolCounts, bitCounts) = _models[model++];
        var symbols = (Cdf16[])start.Symbols.Clone();
        for (int i = 0; i < symbols.Length; i++) Apply(ref symbols[i], symbolCounts.AsSpan(i * 16, 16), confidence);
        var bits = (BitModel[])start.Bits.Clone();
        for (int i = 0; i < bits.Length; i++)
        {
            long zeros = bitCounts[i * 2], total = zeros + bitCounts[i * 2 + 1];
            if (total == 0) continue;
            long p = Divide((UInt128)(ulong)zeros * 65536 + (ulong)(InitialWeight * bits[i].P0), total + InitialWeight);
            bits[i] = new BitModel { P0 = (ushort)Math.Clamp(p, 64, 65472), N = (ushort)confidence };
        }
        var children = new StartState[start.Children.Length];
        for (int i = 0; i < children.Length; i++) children[i] = Apply(start.Children[i], confidence, ref model);
        return new StartState(symbols, bits, start.Words, children);
    }

    private static void Apply(ref Cdf16 table, ReadOnlySpan<long> counts, int confidence)
    {
        long total = 0, sum = 0;
        foreach (long count in counts) total += count;
        if (total == 0) return;
        ref ushort c = ref Cdf16.First(ref table);
        for (int i = 0; i < 15; i++)
        {
            sum += counts[i];
            ref ushort cell = ref Unsafe.Add(ref c, i);
            cell = (ushort)Divide((UInt128)(ulong)sum * 32768 + (ulong)(InitialWeight * cell), total + InitialWeight);
        }
        Unsafe.Add(ref c, 15) = (ushort)confidence;
    }

    // 四捨五入。小数を使わないので、どの環境でも同じファイルになる。
    private static long Divide(UInt128 value, long by) => (long)((value + (ulong)by / 2) / (ulong)by);
}

/// <summary>書かずに、使った表と記号を数える。</summary>
internal struct CountingCoder(ContextLimits limits, UsageCounter? usage) : IContextCoder
{
    private readonly int _maxDepth = limits.MaxDepth;
    private int _depth;

    public static bool IsDecoding => false;

    public readonly int Bit(int bit, ref BitModel m)
    {
        CoderChecks.Bit(bit);
        usage?.Count(bit);
        return bit;
    }

    public readonly int Symbol(int symbol, ref Cdf16 m)
    {
        CoderChecks.Symbol(symbol);
        usage?.Count(symbol);
        return symbol;
    }

    public readonly uint Raw(uint value, int bits)
    {
        CoderChecks.Raw(value, bits);
        return value;
    }

    public readonly uint Uniform(uint value, uint n)
    {
        CoderChecks.Uniform(value, n);
        return value;
    }

    public readonly int Counted(int value, CountTable table)
    {
        CoderChecks.Counted(value, table);
        return value;
    }

    public readonly void Reserve(long count, int bytesPerItem) { }
    public readonly void ReserveBytes(long bytes) { }

    public void Enter()
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        if (++_depth > _maxDepth) Throw.TooDeep(false);
    }

    public void Exit() => _depth--;
}
