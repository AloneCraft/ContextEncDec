using System.Buffers;
using System.Diagnostics.CodeAnalysis;

namespace ContextEncDec;

/// <summary>使った表の番号を受け取る。</summary>
internal abstract class TableLog
{
    /// <summary>モデル 1 つ分の番号を決める。親、子を登録順に呼ぶ。</summary>
    public abstract int NextModel(int symbolTables, int bitTables);

    /// <summary>表が 1 回引かれた。</summary>
    public abstract void AddTable(int model, bool bit, int index);
}

/// <summary>
/// 使った表の番号、確率表を使わない記号の範囲、書いた(読んだ)記号の値を、使った順に記録する。
/// 手本を渡すと、記録する代わりに手本と比べ、最初に違った所を覚える。
/// </summary>
internal sealed class CallLog(CallLog? expected = null) : TableLog
{
    private const int SymbolTable = 1, BitTable = 2, RawBits = 3, UniformRange = 4, CountedTotal = 5, OperationValue = 6;

    private readonly List<ulong> _calls = [];
    private int _models, _count;
    private int _differentAt = -1;
    private bool _differentIsTable;

    /// <summary>書いた記号の数。</summary>
    public int Operations { get; private set; }

    public override int NextModel(int symbolTables, int bitTables) => _models++;

    public override void AddTable(int model, bool bit, int index) => Add(bit ? BitTable : SymbolTable, (ulong)(uint)model << 32 | (uint)index);
    public void AddRaw(int bits) => Add(RawBits, (uint)bits);
    public void AddUniform(uint n) => Add(UniformRange, n);
    public void AddCounted(long total) => Add(CountedTotal, (ulong)total);
    public void AddValue(uint value) { Add(OperationValue, value); Operations++; }

    private void Add(int kind, ulong what)
    {
        ulong call = (ulong)kind << 60 | what;
        if (expected is null) _calls.Add(call);
        else if (_differentAt < 0 && (_count >= expected._calls.Count || expected._calls[_count] != call))
        {
            _differentAt = _count;
            _differentIsTable = kind <= BitTable;
        }
        _count++;
    }

    /// <summary>手本と違った所があれば、その説明を返す。</summary>
    /// <param name="complete">最後まで進んだか。途中で例外になったときは、足りない分を違いとみなさない。</param>
    public string? Difference(bool complete)
    {
        int at = _differentAt;
        bool table = _differentIsTable;
        if (at < 0)
        {
            if (!complete || _count == expected!._calls.Count) return null;
            at = _count;
            table = true;
        }
        if (at < expected!._calls.Count && expected._calls[at] >> 60 > BitTable) table = false;
        if (!table) return $"{at + 1} 番目の書き方(Raw のビット数や、番号の件数)";
        int uses = 1;
        for (int i = 0; i < at; i++) if (expected._calls[i] >> 60 <= BitTable) uses++;
        return $"{uses} 回目に使う表";
    }
}

/// <summary>本物の符号化器や復号器を包み、使い方を記録する。決めた数だけ書いたら、途中で止めることもできる。</summary>
internal ref struct LoggingCoder<TInner>(TInner inner, CallLog log, int stopAfter = int.MaxValue) : IContextCoder
    where TInner : struct, IContextCoder, allows ref struct
{
    public TInner Inner = inner;

    public static bool IsDecoding => TInner.IsDecoding;

    private readonly void Before() { if (log.Operations >= stopAfter) throw new StoppedException(); }
    private readonly int After(int value) { log.AddValue((uint)value); return value; }

    public int Bit(int bit, ref BitModel m) { Before(); return After(Inner.Bit(bit, ref m)); }
    public int Symbol(int symbol, ref Cdf16 m) { Before(); return After(Inner.Symbol(symbol, ref m)); }
    public uint Raw(uint value, int bits) { Before(); log.AddRaw(bits); return (uint)After((int)Inner.Raw(value, bits)); }
    public uint Uniform(uint value, uint n) { Before(); log.AddUniform(n); return (uint)After((int)Inner.Uniform(value, n)); }
    public int Counted(int value, CountTable table) { Before(); log.AddCounted(table.Total); return After(Inner.Counted(value, table)); }
    public void Reserve(long count, int bytesPerItem) => Inner.Reserve(count, bytesPerItem);
    public void ReserveBytes(long bytes) => Inner.ReserveBytes(bytes);
    public void Enter() => Inner.Enter();
    public void Exit() => Inner.Exit();
}

/// <summary>途中で止めるための合図。</summary>
internal sealed class StoppedException : Exception;

/// <summary><see cref="ContextCoder.Verify"/> の中身。</summary>
internal static class Verifier
{
    private const int Stops = 24, Window = 8192;

    public static void Run<T>(T value, ContextModel<T> model, Func<T, T, bool> same)
    {
        try
        {
            // 1 回目を手本にする。ここで出る例外は、値がモデルの範囲外なので、そのまま知らせる。
            var log = new CallLog();
            byte[] bytes = Write(value, model, log);

            // 2 回目。前の 1 通の値が残っていれば、使う表か結果が変わる。
            WriteAgain(value, model, log, bytes);

            // いろいろな所で止めた後にも、もう一度書く。モデルを先に同じ値で使っていると、残った値が 1 回目から
            // 同じになり、続けて書くだけでは見つからないためである。長いデータでは、前のほうだけを比べる。
            int window = Math.Min(log.Operations, Window);
            for (int i = 1; i <= Stops; i++)
            {
                int stopAfter = window * i / (Stops + 1);
                if (stopAfter == 0) continue;
                WritePart(value, model, new CallLog(), stopAfter);
                WriteAgain(value, model, log, bytes, window);
            }
            WriteAgain(value, model, log, bytes);

            // 読み戻しも 2 回行い、復号の側だけに残る値がないかも見る。
            for (int i = 0; i < 2; i++)
            {
                T back = Read(bytes, model, log);
                if (!same(value, back) || !WritesSame(back, model, bytes))
                    Fail("読み戻した値が元と違います。差の基準や覚える値に v を使っていないか、戻り値の組立てに漏れがないかを確かめてください。");
            }
        }
        finally { model.SetLog(null); }
    }

    private static byte[] Write<T>(T value, ContextModel<T> model, CallLog log, int stopAfter = int.MaxValue)
    {
        var buffer = new ArrayBufferWriter<byte>();
        model.SetLog(log);
        model.Reset();
        var coder = new LoggingCoder<RangeEncoder<BufferSink<ArrayBufferWriter<byte>>>>(
            new RangeEncoder<BufferSink<ArrayBufferWriter<byte>>>(new BufferSink<ArrayBufferWriter<byte>>(ref buffer), model.Limits), log, stopAfter);
        model.Code(ref coder, value);
        coder.Inner.Finish();
        return buffer.WrittenSpan.ToArray();
    }

    // stopAfter が全部の記号の数より少なければ、そこまでに使った表と値だけを比べ、バイト列は比べない。
    private static void WriteAgain<T>(T value, ContextModel<T> model, CallLog first, byte[] bytes, int stopAfter = int.MaxValue)
    {
        const string Message = "続けて 2 回書くと、結果が変わります。持ち越す値が初期値に戻っていません。Keep を使ってください。";
        var log = new CallLog(first);
        byte[]? again;
        try { again = WritePart(value, model, log, stopAfter); }
        catch (Exception e) { Fail(Message, e); return; }
        if (log.Difference(complete: again is not null) is not null || again is not null && !again.AsSpan().SequenceEqual(bytes)) Fail(Message);
    }

    /// <summary>決めた数の記号だけを書いて止める。最後まで書けたら、そのバイト列を返す。</summary>
    private static byte[]? WritePart<T>(T value, ContextModel<T> model, CallLog log, int stopAfter)
    {
        try { return Write(value, model, log, stopAfter); }
        catch (StoppedException) { return null; }
    }

    private static bool WritesSame<T>(T back, ContextModel<T> model, byte[] bytes)
    {
        try { return Write(back, model, new CallLog()).AsSpan().SequenceEqual(bytes); }
        catch (Exception e) { Fail("読み戻した値を、もう一度書けません。戻り値の組立てに漏れがないかを確かめてください。", e); return false; }
    }

    private static T Read<T>(byte[] bytes, ContextModel<T> model, CallLog written)
    {
        var log = new CallLog(written);
        model.SetLog(log);
        T back = default!;
        Exception? error = null;
        try
        {
            model.Reset();
            var coder = new LoggingCoder<RangeDecoder>(new RangeDecoder(bytes, model.Limits), log);
            back = model.Code(ref coder, ContextCoder.Blank<T>());
            if (coder.Inner.Finish() != bytes.Length) Throw.Corrupt("書いた長さと、読んだ長さが違います。");
        }
        catch (Exception e) { error = e; }

        // 表の違いは、後で起きた例外の原因でもあるので、先に知らせる。
        if (log.Difference(complete: error is null) is { } difference)
            Fail($"符号化と復号で、{difference}が違います。文脈は Code が返した値だけで決めてください。", error);
        if (error is NullReferenceException or ArgumentNullException)
            Fail("復号のときに、v のメンバーの中へ触っています。先に TCoder.IsDecoding を見てください。", error);
        if (error is not null) Fail($"読み戻せません: {error.Message}", error);
        return back;
    }

    [DoesNotReturn]
    private static void Fail(string message, Exception? inner = null) => throw new InvalidOperationException(message, inner);
}
