using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ApexPack.Buffers;
using MemoryPack;

namespace ContextEncDec;

internal static class TailBytes
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Write(ref byte p, ulong top, int count) { for (int i = 0; i < count; i++) Unsafe.Add(ref p, i) = (byte)(top >> (56 - 8 * i)); }
}

/// <summary>IBufferWriter&lt;byte&gt; (PipeWriter, ArrayBufferWriter など) へ直接書く。</summary>
public ref struct BufferSink<TB> : IWordSink where TB : IBufferWriter<byte>
{
    private ref TB _w; private ref byte _p; private int _left, _used; public long Total;
    public BufferSink(ref TB w) { _w = ref w; _p = ref Unsafe.NullRef<byte>(); }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteWord(uint v)
    {
        if (_left < 4) Next();
        Unsafe.WriteUnaligned(ref _p, BinaryPrimitives.ReverseEndianness(v));
        _p = ref Unsafe.Add(ref _p, 4); _left -= 4; _used += 4;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Next()
    {
        if (_used > 0) { _w.Advance(_used); Total += _used; _used = 0; }
        var s = _w.GetSpan(8); _p = ref MemoryMarshal.GetReference(s); _left = s.Length;
    }
    public void WriteTail(ulong top, int count) { if (_left < count) Next(); TailBytes.Write(ref _p, top, count); _used += count; _w.Advance(_used); Total += _used; _used = 0; _left = 0; }
}

/// <summary>ApexPack の書込み器をそのまま使う。</summary>
public ref struct ApexSink<TW> : IWordSink where TW : struct, IPackBufferWriter, allows ref struct
{
    public TW Writer;
    public ApexSink(TW w) => Writer = w;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteWord(uint v) => Unsafe.WriteUnaligned(ref Writer.GetSpanRef(4), BinaryPrimitives.ReverseEndianness(v));
    public void WriteTail(ulong top, int count) => TailBytes.Write(ref Writer.GetSpanRef(count), top, count);
}

/// <summary>MemoryPack の書込み器をそのまま使う。</summary>
public ref struct MemoryPackSink<TB> : IWordSink where TB : IBufferWriter<byte>
{
    public MemoryPackWriter<TB> Writer;
    public MemoryPackSink(MemoryPackWriter<TB> w) => Writer = w;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteWord(uint v) { Unsafe.WriteUnaligned(ref Writer.GetSpanReference(4), BinaryPrimitives.ReverseEndianness(v)); Writer.Advance(4); }
    public void WriteTail(ulong top, int count) { TailBytes.Write(ref Writer.GetSpanReference(count), top, count); Writer.Advance(count); }
}
