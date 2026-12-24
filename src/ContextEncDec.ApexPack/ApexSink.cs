using System.Runtime.CompilerServices;
using ApexPack.Buffers;

namespace ContextEncDec;

/// <summary>預かった ApexPack の書込み器へ、直接書く。</summary>
internal ref struct ApexSink<TWriter>(TWriter writer) : IWordSink where TWriter : struct, IPackBufferWriter, allows ref struct
{
    public TWriter Writer = writer;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteWord(uint word) => Unsafe.WriteUnaligned(ref Writer.GetSpanRef(4), BigEndian.Swap(word));

    public void WriteTail(ulong topBytes, int count) => BigEndian.WriteTop(ref Writer.GetSpanRef(count), topBytes, count);
}
