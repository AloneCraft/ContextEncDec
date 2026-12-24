using System.Buffers;
using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ApexPack;
using ApexPack.Buffers;

using MemoryPack;
namespace ContextEncDec;

/// <summary>スレッドごとに 1 個だけ持つ学習状態。再入時は新しく作る。</summary>
internal static class ContextCache<TM> where TM : ContextModel, new()
{
    [ThreadStatic] private static TM? t_model;
    public static TM Rent() { var m = t_model ?? new TM(); t_model = null; return m; }
    /// 大きい 1 通のために広がった作業用の領域は、持ち続けない。
    public static void Return(TM m) { if (m.WorkBytes <= 4 << 20) t_model = m; }
}

// ---- MemoryPack ----
public readonly struct MemoryPackContextFormatter<T, TModel> : IMemoryPackFormatter<T> where TModel : ContextModel<T>, new()
{
    public void Serialize<TB>(ref MemoryPackWriter<TB> writer, scoped ref T? value) where TB : IBufferWriter<byte>
    {
        if (value is null) { writer.WriteUnmanaged((byte)0); return; }
        var m = ContextCache<TModel>.Rent();
        try { m.Reset(); } catch { ContextCache<TModel>.Return(m); throw; }           // 使えないモデルなら、書く前に例外にする
        writer.WriteUnmanaged(m.Plan);
        var e = new RangeEncoder<MemoryPackSink<TB>>(new(writer), m.Limits);          // 書込み器を預ける
        try { m.Code(ref e, value); e.Finish(); }
        finally { writer = e.Sink.Writer; ContextCache<TModel>.Return(m); }           // 例外でも必ず返してもらう
    }
    public void Deserialize(ref MemoryPackReader reader, scoped ref T? value)
    {
        byte plan = reader.ReadUnmanaged<byte>();
        if (plan == 0) { value = default; return; }
        reader.GetRemainingSource(out var span, out var sequence);
        var rented = ContextCache<TModel>.Rent();
        try
        {
            var m = rented.Select(plan);
            var d = sequence.IsEmpty ? new RangeDecoder(span, m.Limits) : new RangeDecoder(sequence, m.Limits);
            value = m.Code(ref d, ContextCoder.Blank<T>());
            reader.Advance((int)d.Finish());
        }
        finally { ContextCache<TModel>.Return(rented); }
    }
}
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
public sealed class ContextPackAttribute<T, TModel> : MemoryPackCustomFormatterAttribute<MemoryPackContextFormatter<T, TModel>, T> where TModel : ContextModel<T>, new()
{
    public override MemoryPackContextFormatter<T, TModel> GetFormatter() => default;
}

// ---- ApexPack ----
public readonly struct ApexContextFormatter<T, TModel> : IFormatter<T> where TModel : ContextModel<T>, new()
{
    public static void Write<TW, TT>(ref TW writer, scoped in T value, ref TT tracker) where TW : struct, IPackBufferWriter, allows ref struct where TT : IReferenceTracker, allows ref struct
    {
        if (value is null) { writer.GetSpanRef(1) = 0; return; }
        var m = ContextCache<TModel>.Rent();
        try { m.Reset(); } catch { ContextCache<TModel>.Return(m); throw; }
        writer.GetSpanRef(1) = m.Plan;
        var e = new RangeEncoder<ApexSink<TW>>(new(writer), m.Limits);
        try { m.Code(ref e, value); e.Finish(); }
        finally { writer = e.Sink.Writer; ContextCache<TModel>.Return(m); }           // 返さないと、借りた配列が 2 回返却される
    }
    public static T Read<TR, TT, TG>(ref TR reader, ref TT tracker, ref TG guard) where TR : struct, IPackBufferReader, allows ref struct where TT : IReferenceTracker, allows ref struct where TG : ISecurityGuard, allows ref struct
    {
        byte plan = reader.GetSpanRef(1);
        if (plan == 0) return default!;
        var rented = ContextCache<TModel>.Rent();
        try
        {
            var m = rented.Select(plan);
            TR ahead = reader;                                            // 先読み用の写し(位置だけの値)
            int left = reader.Remaining;
            var d = new GuardedDecoder<TG>(new(MemoryMarshal.CreateReadOnlySpan(in ahead.GetSpanRef(left), left), m.Limits), guard);
            T v;
            try { v = m.Code(ref d, ContextCoder.Blank<T>()); } finally { guard = d.Guard; }
            reader.GetSpanRef((int)d.Inner.Finish());                     // 使った分だけ進める
            return v;
        }
        finally { ContextCache<TModel>.Return(rented); }
    }
}

/// <summary>復号器と ApexPack の守りを一緒に持つ。確保の前に、両方の上限を確かめる。</summary>
internal ref struct GuardedDecoder<TG>(RangeDecoder inner, TG guard) : IContextCoder where TG : ISecurityGuard, allows ref struct
{
    public RangeDecoder Inner = inner; public TG Guard = guard;
    public static bool IsDecoding => true;
    [MethodImpl(MethodImplOptions.AggressiveInlining)] public int Bit(int bit, ref BitModel m) => Inner.Bit(bit, ref m);
    [MethodImpl(MethodImplOptions.AggressiveInlining)] public int Symbol(int symbol, ref Cdf16 m) => Inner.Symbol(symbol, ref m);
    [MethodImpl(MethodImplOptions.AggressiveInlining)] public uint Raw(uint value, int bits) => Inner.Raw(value, bits);
    public uint Uniform(uint v, uint n) => Inner.Uniform(v, n);
    public int Counted(int v, Fenwick f) => Inner.Counted(v, f);
    public void Reserve(long count, int bytesPerItem) { Inner.Reserve(count, bytesPerItem); Guard.AddElements((int)Math.Min(count, int.MaxValue)); }
    public void ReserveBytes(long bytes) => Inner.ReserveBytes(bytes);    // 文字列のバイト数は、要素の数に数えない
    public void Enter() { Inner.Enter(); Guard.EnterDepth(); }
    public void Exit() { Inner.Exit(); Guard.ExitDepth(); }
}

// ---- Stream ----
internal static class StreamFormat
{
    public const uint Magic = 0x31445843;      // "CXD1"
    public const int Header = 16, BlockHeader = 8, MaxBlock = 64 << 20;
    public static uint Crc(uint crc, ReadOnlySpan<byte> s)
    {
        foreach (ulong w in MemoryMarshal.Cast<byte, ulong>(s)) crc = BitOperations.Crc32C(crc, w);
        foreach (byte b in s[(s.Length & ~7)..]) crc = BitOperations.Crc32C(crc, b);
        return crc;
    }
}

/// <summary>塊の列を書く。Complete を呼ばずに閉じると、読む側は「途中で切れた」と判断する。</summary>
public sealed class ContextStreamWriter<T> : IDisposable
{
    private readonly Stream _stream; private readonly ContextModel<T> _model; private readonly bool _independent; private readonly uint _seed;
    private byte[]? _buffer = ArrayPool<byte>.Shared.Rent(64 * 1024); private uint _crc; private bool _broken; private long _resets;

    public ContextStreamWriter(Stream stream, ContextModel<T> model, bool independentBlocks = false)
    {
        _stream = stream; _model = model; _independent = independentBlocks;
        ulong id = model.Fingerprint; _crc = _seed = (uint)id;
        Span<byte> h = stackalloc byte[StreamFormat.Header]; h.Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(h, StreamFormat.Magic); h[4] = 1; h[5] = (byte)(1 | (independentBlocks ? 2 : 0)); h[6] = model.Plan;
        BinaryPrimitives.WriteUInt64LittleEndian(h[8..], id);
        stream.Write(h);
        model.Reset(); _resets = model.Resets;
    }
    public void WriteBlock(ReadOnlySpan<T> items)
    {
        ObjectDisposedException.ThrowIf(_buffer is null, this);
        if (_broken) throw new InvalidOperationException("前の書込みが失敗したので、続きは書けません。");
        if (items.IsEmpty) return;
        _broken = true;                                                   // 最後まで終わったら戻す
        if (_independent) { _model.Reset(); _crc = _seed; }
        else if (_model.Resets != _resets) throw new InvalidOperationException("書込みの途中で、モデルがほかで使われました。Stream には専用のモデルを渡してください。");
        var sink = new Growing(_buffer, StreamFormat.BlockHeader);
        try
        {
            var e = new RangeEncoder<BufferSink<Growing>>(new(ref sink), _model.Limits);
            foreach (var v in items) _model.Code(ref e, v);
            e.Finish();
        }
        finally { _buffer = sink.Buffer; }
        int body = sink.Written - StreamFormat.BlockHeader;
        if (body > StreamFormat.MaxBlock) throw new InvalidOperationException("塊が大きすぎます。小さく分けてください。");
        BinaryPrimitives.WriteInt32LittleEndian(_buffer, body); BinaryPrimitives.WriteInt32LittleEndian(_buffer.AsSpan(4), items.Length);
        End(sink.Written);
        _broken = false;
    }
    /// <summary>終わりの印を書く。</summary>
    public void Complete()
    {
        ObjectDisposedException.ThrowIf(_buffer is null, this);
        if (_broken) throw new InvalidOperationException("前の書込みが失敗したので、終わりの印は書けません。");
        _broken = true; _buffer.AsSpan(0, StreamFormat.BlockHeader).Clear();
        if (_independent) _crc = _seed;
        End(StreamFormat.BlockHeader);
    }
    private void End(int n)
    {
        _crc = StreamFormat.Crc(_crc, _buffer.AsSpan(0, n));
        if (_buffer!.Length < n + 4) { var b = ArrayPool<byte>.Shared.Rent(n + 4); _buffer.AsSpan(0, n).CopyTo(b); ArrayPool<byte>.Shared.Return(_buffer); _buffer = b; }
        BinaryPrimitives.WriteUInt32LittleEndian(_buffer.AsSpan(n), _crc);
        _stream.Write(_buffer, 0, n + 4);
    }
    public void Dispose() { if (_buffer is { } b) { _buffer = null; ArrayPool<byte>.Shared.Return(b); } }

    private struct Growing(byte[] buffer, int start) : IBufferWriter<byte>
    {
        public byte[] Buffer = buffer; public int Written = start;
        public void Advance(int n) => Written += n;
        public Span<byte> GetSpan(int hint = 0)
        {
            if (Buffer.Length - Written < hint) { var b = ArrayPool<byte>.Shared.Rent(Buffer.Length * 2); Buffer.AsSpan(0, Written).CopyTo(b); ArrayPool<byte>.Shared.Return(Buffer); Buffer = b; }
            return Buffer.AsSpan(Written);
        }
        public Memory<byte> GetMemory(int hint = 0) => throw new NotSupportedException();
    }
}

public sealed class ContextStreamReader<T>
{
    private readonly Stream _stream; private readonly ContextModel<T> _model; private readonly bool _independent; private readonly uint _seed;
    private byte[] _buffer = new byte[4096]; private uint _crc; private bool _broken, _ended; private readonly long _resets;

    public ContextStreamReader(Stream stream, ContextModel<T> model)
    {
        _stream = stream; Fill(0, StreamFormat.Header); var h = _buffer.AsSpan(0, StreamFormat.Header);
        if (BinaryPrimitives.ReadUInt32LittleEndian(h) != StreamFormat.Magic) throw new InvalidDataException("この形式の Stream ではありません。");
        if (h[4] != 1 || (h[5] & ~3) != 0 || (h[5] & 1) == 0 || h[7] != 0) throw new InvalidDataException("新しい版で書かれています。");
        _independent = (h[5] & 2) != 0;
        ulong id = BinaryPrimitives.ReadUInt64LittleEndian(h[8..]);
        _model = model.Select(h[6]);
        if (_model.Fingerprint != id) throw new InvalidDataException("書いたときと計画の中身が違います。計画番号の増やし忘れか、事前学習の違いです。");
        _crc = _seed = (uint)id; _model.Reset(); _resets = _model.Resets;
    }
    /// <summary>1 塊を読んで into に足す。終わりの印まで読んだら false。</summary>
    public bool ReadBlock(List<T> into)
    {
        if (_ended) return false;
        if (_broken) throw new InvalidOperationException("前の読込みが失敗したので、続きは読めません。");
        _broken = true;
        Fill(0, StreamFormat.BlockHeader);
        int body = BinaryPrimitives.ReadInt32LittleEndian(_buffer), count = BinaryPrimitives.ReadInt32LittleEndian(_buffer.AsSpan(4));
        if (body is < 0 or > StreamFormat.MaxBlock || count < 0 || body == 0 != (count == 0)) throw new InvalidDataException("塊の見出しが壊れています。");
        Fill(StreamFormat.BlockHeader, body + 4);
        if (_independent) { _crc = _seed; _model.Reset(); }
        else if (body > 0 && _model.Resets != _resets) throw new InvalidOperationException("読込みの途中で、モデルがほかで使われました。Stream には専用のモデルを渡してください。");
        _crc = StreamFormat.Crc(_crc, _buffer.AsSpan(0, StreamFormat.BlockHeader + body));
        if (_crc != BinaryPrimitives.ReadUInt32LittleEndian(_buffer.AsSpan(StreamFormat.BlockHeader + body))) throw new InvalidDataException("検査値が合いません。データが壊れています。");
        _broken = false;
        if (body == 0) { _ended = true; return false; }
        _broken = true;
        var d = new RangeDecoder(_buffer.AsSpan(StreamFormat.BlockHeader, body), _model.Limits);
        d.Reserve(count, Unsafe.SizeOf<T>() + ContextCoder.ObjectBytes<T>());
        int before = into.Count;
        try
        {
            for (int i = 0; i < count; i++) into.Add(_model.Code(ref d, ContextCoder.Blank<T>()));
            if (d.Finish() != body) throw new InvalidDataException("塊の終わりが合いません。");
            _broken = false;
        }
        finally { if (_broken) into.RemoveRange(before, into.Count - before); }      // 途中までの値を残さない
        return true;
    }
    // 宣言された長さを信用せず、届いた分だけ広げる。
    private void Fill(int at, int n)
    {
        while (n > 0)
        {
            if (_buffer.Length == at) Array.Resize(ref _buffer, at * 2);
            int got = _stream.Read(_buffer, at, Math.Min(n, _buffer.Length - at));
            if (got == 0) throw new InvalidDataException("終わりの印の前で、データが切れています。");
            at += got; n -= got;
        }
    }
}
