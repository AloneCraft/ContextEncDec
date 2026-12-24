using System.Buffers;
using System.Runtime.CompilerServices;
using MemoryPack;

namespace ContextEncDec;

/// <summary>預かった MemoryPack の書込み器へ、直接書く。</summary>
internal ref struct MemoryPackSink<TBufferWriter>(MemoryPackWriter<TBufferWriter> writer) : IWordSink where TBufferWriter : IBufferWriter<byte>
{
    public MemoryPackWriter<TBufferWriter> Writer = writer;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteWord(uint word)
    {
        Unsafe.WriteUnaligned(ref Writer.GetSpanReference(4), BigEndian.Swap(word));
        Writer.Advance(4);
    }

    public void WriteTail(ulong topBytes, int count)
    {
        BigEndian.WriteTop(ref Writer.GetSpanReference(count), topBytes, count);
        Writer.Advance(count);
    }
}
