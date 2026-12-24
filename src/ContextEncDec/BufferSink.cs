using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ContextEncDec;

internal static class BigEndian
{
    /// <summary>手元の並びと、上位のバイトから並べた形とを入れ替える。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Swap(uint word) => BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness(word) : word;

    /// <summary>上位から <paramref name="count"/> バイトを書く。</summary>
    public static void WriteTop(ref byte to, ulong value, int count)
    {
        for (int i = 0; i < count; i++) Unsafe.Add(ref to, i) = (byte)(value >> (56 - 8 * i));
    }
}

/// <summary><see cref="IBufferWriter{T}"/> へ直接書く。借りた領域を使い切るたびに、使った分だけ先へ進める。</summary>
internal ref struct BufferSink<TWriter>(ref TWriter writer) : IWordSink where TWriter : IBufferWriter<byte>
{
    private readonly ref TWriter _writer = ref writer;
    private ref byte _next;
    private int _left, _used;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteWord(uint word)
    {
        if (_left < 4) Rent();
        Unsafe.WriteUnaligned(ref _next, BigEndian.Swap(word));
        _next = ref Unsafe.Add(ref _next, 4);
        _left -= 4;
        _used += 4;
    }

    public void WriteTail(ulong topBytes, int count)
    {
        if (_left < count) Rent();
        BigEndian.WriteTop(ref _next, topBytes, count);
        _writer.Advance(_used + count);
        _used = _left = 0;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Rent()
    {
        if (_used > 0) { _writer.Advance(_used); _used = 0; }
        var span = _writer.GetSpan(8);
        _next = ref MemoryMarshal.GetReference(span);
        _left = span.Length;
    }
}
