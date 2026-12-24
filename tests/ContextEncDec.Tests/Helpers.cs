using System.Buffers;

namespace ContextEncDec.Tests;

/// <summary>決まった大きさに分けて貸す書込み先。</summary>
public sealed class ChunkWriter(int chunk) : IBufferWriter<byte>
{
    private readonly List<byte> _written = [];
    private byte[] _lent = [];
    public void Advance(int count) { _written.AddRange(_lent.AsSpan(0, count)); _lent = []; }
    public Memory<byte> GetMemory(int sizeHint = 0) => _lent = new byte[Math.Max(chunk, sizeHint)];
    public Span<byte> GetSpan(int sizeHint = 0) => GetMemory(sizeHint).Span;
    public byte[] ToArray() => [.. _written];
}

internal sealed class Segment : ReadOnlySequenceSegment<byte>
{
    /// <summary>決まった大きさに分けた入力を作る。空の領域も混ぜる。</summary>
    public static ReadOnlySequence<byte> Split(byte[] bytes, int size)
    {
        Segment first = new(), last = first;
        for (int i = 0; i < bytes.Length; i += size)
        {
            last = last.Add(bytes.AsMemory(i, Math.Min(size, bytes.Length - i)));
            if (i % 3 == 0) last = last.Add(default);
        }
        return new ReadOnlySequence<byte>(first, 0, last, last.Memory.Length);
    }

    private Segment Add(ReadOnlyMemory<byte> memory)
    {
        var next = new Segment { Memory = memory, RunningIndex = RunningIndex + Memory.Length };
        Next = next;
        return next;
    }
}

internal static class Check
{
    /// <summary>往復して同じ値に戻り、書き間違いの検査も通ることを確かめる。戻り値は書いたバイト列。</summary>
    public static byte[] RoundTrip<T>(T value, ContextModel<T> model, Func<T, T, bool>? same = null)
    {
        same ??= EqualityComparer<T>.Default.Equals;
        byte[] bytes = ContextCoder.Encode(value, model);
        Assert.True(same(value, ContextCoder.Decode(bytes, model)), "読み戻した値が違う");
        ContextCoder.Verify(value, model, same);
        double bits = ContextCoder.Measure(value, model);
        // 終わりで足されるのは、切上げと合わせて 5 バイトまで。反対側の差は、整数の割り算の切捨ての分だけ。
        Assert.InRange(bytes.Length * 8 - bits, -0.001 * bits - 1, 0.001 * bits + 40);
        return bytes;
    }

    /// <summary>読んで、値を返すか、壊れた入力として断るかのどちらかになることを確かめる。</summary>
    public static bool ReadsOrRefuses<T>(byte[] bytes, ContextModel<T> model)
    {
        try { ContextCoder.Decode(bytes, model); return true; }
        catch (InvalidDataException) { return false; }
    }
}
