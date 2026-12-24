using System.Buffers;
using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace ContextEncDec;

/// <summary>Stream の形式(仕様書 8.3 節)のうち、書く側と読む側で共通の部分。</summary>
internal static class StreamFormat
{
    public const int HeaderBytes = 16, BlockHeaderBytes = 8, ChecksumBytes = 4;
    public const int MaxBody = 64 << 20;
    public const byte Version = 1, HasChecksum = 1, Independent = 2;

    public static ReadOnlySpan<byte> Magic => "CXD1"u8;

    /// <summary>CRC32C。初期値や、最後の反転は加えない。</summary>
    public static uint Checksum(uint crc, ReadOnlySpan<byte> bytes)
    {
        for (; bytes.Length >= 8; bytes = bytes[8..]) crc = BitOperations.Crc32C(crc, BinaryPrimitives.ReadUInt64LittleEndian(bytes));
        foreach (byte b in bytes) crc = BitOperations.Crc32C(crc, b);
        return crc;
    }
}

/// <summary>塊 1 個分を溜める、借りた配列。先頭に、長さと件数を入れる場所を空けておく。</summary>
internal struct BlockBuffer : IBufferWriter<byte>
{
    private const int FirstSize = 64 << 10;

    private byte[]? _array;
    private int _count;

    public readonly int BodyBytes => _count - StreamFormat.BlockHeaderBytes;

    public void Start()
    {
        _array ??= ArrayPool<byte>.Shared.Rent(FirstSize);
        _count = StreamFormat.BlockHeaderBytes;
    }

    public void Advance(int count)
    {
        _count += count;
        if (BodyBytes > StreamFormat.MaxBody) TooLarge();
    }

    public Memory<byte> GetMemory(int sizeHint = 0) { Grow(sizeHint); return _array.AsMemory(_count); }
    public Span<byte> GetSpan(int sizeHint = 0) { Grow(sizeHint); return _array.AsSpan(_count); }

    private void Grow(int sizeHint)
    {
        int needed = _count + Math.Max(sizeHint, 8);
        if (needed <= _array!.Length) return;
        if (BodyBytes >= StreamFormat.MaxBody) TooLarge();
        byte[] larger = ArrayPool<byte>.Shared.Rent(Math.Max(needed, _array.Length * 2));
        _array.AsSpan(0, _count).CopyTo(larger);
        ArrayPool<byte>.Shared.Return(_array);
        _array = larger;
    }

    private static void TooLarge() => throw new InvalidOperationException("1 塊の大きさが 64 MiB を超えます。塊を小さく分けてください。");

    /// <summary>長さ、件数、検査値を付けて、書き出す形にする。</summary>
    public ReadOnlySpan<byte> Finish(int items, ref uint checksum)
    {
        BinaryPrimitives.WriteInt32LittleEndian(_array, BodyBytes);
        BinaryPrimitives.WriteInt32LittleEndian(_array.AsSpan(4), items);
        checksum = StreamFormat.Checksum(checksum, _array.AsSpan(0, _count));
        BinaryPrimitives.WriteUInt32LittleEndian(GetSpan(StreamFormat.ChecksumBytes), checksum);
        return _array.AsSpan(0, _count + StreamFormat.ChecksumBytes);
    }

    public void Return()
    {
        if (_array is { } array) ArrayPool<byte>.Shared.Return(array);
        _array = null;
    }
}

/// <summary>
/// 一覧を塊に分けて Stream へ書く。学習は塊をまたいで続く。
/// モデルは、書き終わるまでほかに使わない。例外が出たら、以後は使えない。
/// </summary>
/// <typeparam name="T">要素の型。</typeparam>
public sealed class ContextStreamWriter<T> : IDisposable
{
    private readonly Stream _stream;
    private readonly ContextModel<T> _model;
    private readonly bool _independent;
    private readonly uint _firstChecksum;
    private BlockBuffer _buffer;
    private uint _checksum;
    private long _generation;
    private bool _failed, _completed, _disposed;

    /// <summary>見出しを書いて始める。</summary>
    /// <param name="stream">書込み先。閉じるのは、呼んだ側の役目である。</param>
    /// <param name="model">要素のモデル。</param>
    /// <param name="independentBlocks">塊ごとに学習を初期化し、途中の塊から読めるようにする。縮みにくくなり、塊の抜けや入れ替わりも見つからなくなる。</param>
    public ContextStreamWriter(Stream stream, ContextModel<T> model, bool independentBlocks = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(model);
        if (independentBlocks && model.HasOwnKeys) throw new ArgumentException("番号表を持つモデルでは、塊ごとの初期化は使えません。塊ごとに番号表が空になるためです。", nameof(independentBlocks));
        model.Reset();                                   // 使えないモデルなら、書く前に例外になる
        ulong fingerprint = model.Fingerprint;

        Span<byte> header = stackalloc byte[StreamFormat.HeaderBytes];
        StreamFormat.Magic.CopyTo(header);
        header[4] = StreamFormat.Version;
        header[5] = (byte)(StreamFormat.HasChecksum | (independentBlocks ? StreamFormat.Independent : 0));
        header[6] = model.Plan;
        header[7] = 0;
        BinaryPrimitives.WriteUInt64LittleEndian(header[8..], fingerprint);
        stream.Write(header);

        _stream = stream;
        _model = model;
        _independent = independentBlocks;
        _checksum = _firstChecksum = (uint)fingerprint;
        _generation = model.Generation;
    }

    /// <summary>1 塊を書く。0 件なら何も書かない。</summary>
    public void WriteBlock(ReadOnlySpan<T> items)
    {
        CheckUsable();
        if (items.IsEmpty) return;
        _failed = true;                                  // 途中で例外が出たら、このままにする
        CheckModel();
        if (_independent)
        {
            _model.Reset();
            _generation = _model.Generation;
            _checksum = _firstChecksum;
        }

        _buffer.Start();
        var encoder = new RangeEncoder<BufferSink<BlockBuffer>>(new BufferSink<BlockBuffer>(ref _buffer), _model.Limits);
        foreach (var item in items) _model.Code(ref encoder, item);
        encoder.Finish();
        CheckModel();                                    // 読めない塊を書き出す前に気づく
        _stream.Write(_buffer.Finish(items.Length, ref _checksum));
        _failed = false;
    }

    /// <summary>終わりの印を書く。忘れると、読む側で例外になる。</summary>
    public void Complete()
    {
        CheckUsable();
        _failed = true;
        Span<byte> end = stackalloc byte[StreamFormat.BlockHeaderBytes + StreamFormat.ChecksumBytes];
        end.Clear();
        uint checksum = StreamFormat.Checksum(_independent ? _firstChecksum : _checksum, end[..StreamFormat.BlockHeaderBytes]);
        BinaryPrimitives.WriteUInt32LittleEndian(end[StreamFormat.BlockHeaderBytes..], checksum);
        _stream.Write(end);
        _failed = false;
        _completed = true;
    }

    private void CheckModel()
    {
        if (_model.Generation != _generation) throw new InvalidOperationException("書いている途中で、モデルがほかで使われました。この書込み器には、専用のモデルを渡してください。");
    }

    private void CheckUsable()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_completed) throw new InvalidOperationException("終わりの印を書いた後です。");
        if (_failed) throw new InvalidOperationException("前の書込みで例外が出たため、この書込み器は使えません。最初から書き直してください。");
    }

    /// <summary>借りた領域を返す。終わりの印は書かず、Stream も閉じない。</summary>
    public void Dispose()
    {
        _disposed = true;
        _buffer.Return();
    }
}

/// <summary>
/// <see cref="ContextStreamWriter{T}"/> で書いた Stream を、塊ごとに読む。
/// モデルは、読み終わるまでほかに使わない。例外が出たら、以後は使えない。
/// </summary>
/// <typeparam name="T">要素の型。</typeparam>
public sealed class ContextStreamReader<T>
{
    private const int FirstRead = 64 << 10;

    private readonly Stream _stream;
    private readonly ContextModel<T> _model;
    private readonly bool _independent;
    private readonly uint _firstChecksum;
    private uint _checksum;
    private long _generation;
    private bool _failed, _ended;

    /// <summary>見出しを読んで始める。計画が合わなければ、復号を始めずに例外にする。</summary>
    /// <param name="stream">読込み元。終わりの印より後ろは読まない。</param>
    /// <param name="model">要素のモデル。古い計画のデータなら、<see cref="ContextModel{T}.ForPlan"/> が返すモデルを使う。</param>
    public ContextStreamReader(Stream stream, ContextModel<T> model)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(model);
        Span<byte> header = stackalloc byte[StreamFormat.HeaderBytes];
        Fill(stream, header);
        if (!header[..4].SequenceEqual(StreamFormat.Magic)) Throw.Corrupt("ContextEncDec の Stream ではありません。");
        if (header[4] != StreamFormat.Version) Throw.Corrupt($"知らない版です({header[4]})。");
        int flags = header[5];
        if ((flags & StreamFormat.HasChecksum) == 0 || (flags & ~(StreamFormat.HasChecksum | StreamFormat.Independent)) != 0 || header[7] != 0) Throw.Corrupt("見出しの旗か、予約の場所が正しくありません。");

        model = model.Select(header[6]);
        model.Reset();
        ulong fingerprint = model.Fingerprint;
        if (BinaryPrimitives.ReadUInt64LittleEndian(header[8..]) != fingerprint)
            Throw.Corrupt("計画の中身が違います。表の宣言を変えたのに Plan を増やしていないか、事前学習が違います。");
        _independent = (flags & StreamFormat.Independent) != 0;
        if (_independent && model.HasOwnKeys) Throw.Corrupt("番号表を持つモデルのデータに、塊ごとの初期化の旗が付いています。");

        _stream = stream;
        _model = model;
        _checksum = _firstChecksum = (uint)fingerprint;
        _generation = model.Generation;
    }

    /// <summary>次の 1 塊を読み、一覧の後ろに足す。例外のときは、足した分を取り除く。</summary>
    /// <returns>塊を読んだら true。終わりの印に着いたら false。</returns>
    public bool ReadBlock(List<T> into)
    {
        ArgumentNullException.ThrowIfNull(into);
        if (_failed) throw new InvalidOperationException("前の読込みで例外が出たため、この読込み器は使えません。");
        if (_ended) return false;
        _failed = true;                                  // 途中で例外が出たら、このままにする
        CheckModel();

        Span<byte> head = stackalloc byte[StreamFormat.BlockHeaderBytes];
        Fill(_stream, head);
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(head), items = BinaryPrimitives.ReadUInt32LittleEndian(head[4..]);
        if (length > StreamFormat.MaxBody || (length == 0) != (items == 0)) Throw.Corrupt("塊の長さか件数が正しくありません。");

        byte[] body = ReadBody((int)length + StreamFormat.ChecksumBytes);
        try
        {
            if (_independent) _checksum = _firstChecksum;
            _checksum = StreamFormat.Checksum(StreamFormat.Checksum(_checksum, head), body.AsSpan(0, (int)length));
            if (BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan((int)length)) != _checksum) Throw.Corrupt("検査値が合いません。データが壊れているか、塊が抜けています。");
            if (length > 0) Decode(body.AsSpan(0, (int)length), items, into);
        }
        finally { ArrayPool<byte>.Shared.Return(body); }

        _ended = length == 0;
        _failed = false;
        return !_ended;
    }

    private void Decode(ReadOnlySpan<byte> body, uint items, List<T> into)
    {
        if (_independent)
        {
            _model.Reset();
            _generation = _model.Generation;
        }
        int before = into.Count;
        try
        {
            var decoder = new RangeDecoder(body, _model.Limits);
            decoder.Reserve(items, Unsafe.SizeOf<T>() + ContextCoder.ObjectBytes<T>());
            for (uint i = 0; i < items; i++) into.Add(_model.Code(ref decoder, ContextCoder.Blank<T>()));
            CheckModel();
            if (decoder.Finish() != body.Length) Throw.Corrupt("塊の長さと、読んだ長さが違います。");
        }
        catch
        {
            into.RemoveRange(before, into.Count - before);
            throw;
        }
    }

    private void CheckModel()
    {
        if (_model.Generation != _generation) throw new InvalidOperationException("読んでいる途中で、モデルがほかで使われました。この読込み器には、専用のモデルを渡してください。");
    }

    /// <summary>借りた配列に読む。書かれた長さを信用せず、読めた分だけ広げる。</summary>
    private byte[] ReadBody(int length)
    {
        byte[] bytes = ArrayPool<byte>.Shared.Rent(Math.Min(length, FirstRead));
        try
        {
            for (int read = 0; ;)
            {
                int end = Math.Min(length, bytes.Length);
                Fill(_stream, bytes.AsSpan(read, end - read));
                if (end == length) return bytes;
                byte[] larger = ArrayPool<byte>.Shared.Rent((int)Math.Min(length, end * 2L));
                bytes.AsSpan(0, end).CopyTo(larger);
                ArrayPool<byte>.Shared.Return(bytes);
                bytes = larger;
                read = end;
            }
        }
        catch
        {
            ArrayPool<byte>.Shared.Return(bytes);
            throw;
        }
    }

    private static void Fill(Stream stream, Span<byte> bytes)
    {
        if (stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false) < bytes.Length) Throw.Corrupt("終わりの印の前で、データが切れています。");
    }
}
