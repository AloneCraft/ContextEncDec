using System.Buffers;
using ApexPack;
using ContextEncDec.Hosts.Probe;
using ContextEncDec.Probe;
using MemoryPack;

namespace ContextEncDec.Hosts.Tests;

/// <summary>試験で使う書込み先と読込み元。</summary>
internal static class Hosts
{
    public static readonly SecurityOptions Loose = SecurityOptions.Default;

    public static Report NewReport(int count, ulong seed = 3) => new() { Title = "報告", Sales = Samples.Sales(count, seed), Checksum = count * 7 };

    public static bool Same(Report a, Report b) => a.Title == b.Title && a.Checksum == b.Checksum && (a.Sales is null ? b.Sales is null : b.Sales is not null && a.Sales.SequenceEqual(b.Sales));

    /// <summary>決まった大きさごとに分かれた入力。空の領域も混ぜる。</summary>
    public static ReadOnlySequence<byte> Split(byte[] bytes, int size)
    {
        var first = new Segment([], null);
        var last = first;
        int n = 0;
        foreach (byte[] part in bytes.Chunk(size))
        {
            last = new Segment(part, last);
            if (n++ % 3 == 0) last = new Segment([], last);
        }
        return new(first, 0, last, last.Memory.Length);
    }

    private sealed class Segment : ReadOnlySequenceSegment<byte>
    {
        public Segment(byte[] bytes, Segment? previous)
        {
            Memory = bytes;
            if (previous is null) return;
            RunningIndex = previous.RunningIndex + previous.Memory.Length;
            previous.Next = this;
        }
    }

    /// <summary>頼まれた大きさちょうどの領域だけを貸し、先へ進めた後は、貸した領域を壊す書込み先。</summary>
    public sealed class Stingy : IBufferWriter<byte>
    {
        private readonly List<byte> _written = [];
        private byte[] _lent = [];
        public byte[] Written => [.. _written];
        public void Advance(int count)
        {
            _written.AddRange(_lent.AsSpan(0, count));
            _lent.AsSpan().Fill(0xEE);
            _lent = _lent[count..];
        }
        public Memory<byte> GetMemory(int sizeHint = 0) => _lent = new byte[Math.Max(1, sizeHint)];
        public Span<byte> GetSpan(int sizeHint = 0) => GetMemory(sizeHint).Span;
    }
}
