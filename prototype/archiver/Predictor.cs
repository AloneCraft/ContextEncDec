using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace ContextEncDec.Archiver;

/// <summary>中身の種類。種類ごとに、手がかりの選び方を変える。</summary>
public enum ContentKind { Text, Table, Binary }

/// <summary>
/// 次の 1 ビットを、いくつもの手がかりから予想して混ぜる。整数だけで計算するので、どの環境でも同じ結果になる。
/// ライブラリには依存しない。予想は 0〜1023 の段に丸め、<c>Flag</c> の文脈として渡す。
/// </summary>
internal sealed unsafe class Predictor
{
    public const int Levels = 1024;

    private const int Orders = 9, Inputs = 24, MinMatch = 6;     // 入力は 8 の倍数にそろえる
    private const int BucketBits = 18;                           // 1 つの手がかりに 2^18 個 × 64 バイト = 16 MiB

    private static readonly short[] s_stretch = MakeStretch();
    private static readonly int[] s_divide = [.. Enumerable.Range(0, 256).Select(n => 65536 * 2 / (2 * n + 3))];

    private readonly ContentKind _kind;
    private readonly uint[] _slots;
    private readonly int* _slot;                                 // 64 バイト境界にそろえた表
    private readonly int[] _bucket = new int[Orders], _at = new int[Orders], _mapAt = new int[Orders];
    private readonly uint[] _hash = new uint[Orders];
    private readonly ushort[] _map = new ushort[Orders * 32 * 64];   // 手がかりごとの (見た回数, 予想) → 実際の出やすさ
    private readonly int[] _x = new int[Inputs];
    private readonly int[][] _weights;
    private readonly int[] _set = new int[3], _output = new int[3];
    private static readonly int[] s_sets = [64 * 3, 256, 256 * 8];

    private byte[] _past = new byte[1 << 16];
    private int _count;
    private readonly int[] _places = new int[1 << 20];
    private int _matchAt, _matchLength, _expected;
    private readonly ushort[] _matchMap = new ushort[64 * 2];
    private int _matchMapAt = -1;

    private int _c0 = 1, _bits;
    private uint _c4, _c8, _word, _lastWord;
    private int _rowStart, _previousRow, _column, _field;
    private uint _fieldHash;

    public Predictor(ContentKind kind)
    {
        _kind = kind;
        _slots = GC.AllocateArray<uint>((Orders << BucketBits << 4) + 16, pinned: true);
        nint p = (nint)Unsafe.AsPointer(ref _slots[0]);
        _slot = (int*)(p + 63 & ~63);
        _weights = [.. s_sets.Select(n => new int[n * Inputs])];
        foreach (int[] w in _weights) Array.Fill(w, 1 << 14);
        for (int i = 0; i < _map.Length; i++) _map[i] = (ushort)((i & 63) * 1024 + 512);
        for (int i = 0; i < 64; i++) { _matchMap[i * 2] = 32768; _matchMap[i * 2 + 1] = (ushort)(65535 - 32768 / (i + 2)); }
        StartByte();
        StartNibble();
    }

    /// <summary>次のビットが 1 である見込みを、0〜1023 の段で返す。</summary>
    public int Predict()
    {
        int[] x = _x;
        for (int i = 0; i < Orders; i++)
        {
            uint s = (uint)_slot[_at[i]];
            int n = (int)(s & 255), p = (int)(s >> 16);
            if (n == 0) { x[i * 2] = x[i * 2 + 1] = 0; _mapAt[i] = -1; continue; }
            int m = _mapAt[i] = (i * 32 + Math.Min(n, 31)) * 64 + (p >> 10);
            x[i * 2] = s_stretch[p >> 4];
            x[i * 2 + 1] = s_stretch[_map[m] >> 4];
        }
        const int M = Orders * 2;
        x[M] = x[M + 1] = 0;
        x[M + 2] = 256;
        _matchMapAt = -1;
        int length = 0;
        if (_matchLength > 0 && (_expected + 256) >> (8 - _bits) == _c0)
        {
            length = Math.Min(15, BitOperations.Log2((uint)_matchLength) * 2 + (_matchLength >= 24 ? 1 : 0));
            int bucket = Math.Min(_matchLength, 32) + (_matchLength > 32 ? Math.Min(31, _matchLength >> 5) : 0);
            _matchMapAt = bucket * 2 + 1;
            int st = s_stretch[_matchMap[_matchMapAt] >> 4];
            bool one = (_expected >> (7 - _bits) & 1) != 0;
            x[M] = one ? st : -st;
            x[M + 1] = one ? Math.Min(_matchLength, 32) * 32 : -Math.Min(_matchLength, 32) * 32;
        }

        int side = _kind switch { ContentKind.Table => Math.Min(_field, 2), ContentKind.Binary => _count & 1, _ => 0 };
        _set[0] = (side * 64 + length * 4 + Math.Min(3, _bits >> 1)) * Inputs;
        _set[1] = _c0 * Inputs;
        _set[2] = ((int)(_c4 & 255) * 8 + _bits) * Inputs;
        int sum = 0;
        for (int k = 0; k < 3; k++) { int o = Dot(x, _weights[k], _set[k]); _output[k] = Squash(o); sum += o; }
        return (Math.Clamp(sum / 3, -2047, 2047) + 2048) >> 2;
    }

    /// <summary>実際のビットで学ぶ。</summary>
    public void Update(int bit)
    {
        for (int k = 0; k < 3; k++) Learn(_x, _weights[k], _set[k], ((bit << 16) - _output[k]) * 3 >> 3);
        int target = bit == 0 ? 0 : 65535;
        for (int i = 0; i < Orders; i++)
        {
            ref int slot = ref _slot[_at[i]];
            uint s = (uint)slot;
            int n = (int)(s & 255), p = (int)(s >> 16);
            if (n == 0) p = 32768;
            p = Math.Clamp(p + (int)((long)(target - p) * s_divide[n] >> 16), 32, 65503);
            if (n < (_kind == ContentKind.Binary ? 60 : 120)) n++;
            slot = (int)((uint)p << 16 | (uint)n);
            if (_mapAt[i] is int m and >= 0) _map[m] += (ushort)((target - _map[m]) / 64);
        }
        if (_matchMapAt >= 0)
        {
            bool hit = (_expected >> (7 - _bits) & 1) == bit;
            _matchMap[_matchMapAt] += (ushort)(((hit ? 65535 : 0) - _matchMap[_matchMapAt]) / 64);
            if (!hit) _matchLength = 0;
        }

        _c0 = _c0 << 1 | bit;
        if (++_bits == 8) { EndByte((byte)_c0); _c0 = 1; _bits = 0; StartByte(); StartNibble(); }
        else if (_bits == 4) StartNibble();
        else
        {
            int node = (_bits < 4 ? _c0 : 1 << _bits - 4 | _c0 & (1 << _bits - 4) - 1);
            for (int i = 0; i < Orders; i++) _at[i] = _bucket[i] + node;
        }
    }

    private void EndByte(byte b)
    {
        if (_count == _past.Length) Array.Resize(ref _past, _past.Length * 2);
        _past[_count++] = b;
        _c8 = _c8 << 8 | _c4 >> 24;
        _c4 = _c4 << 8 | b;

        bool letter = (uint)((b | 32) - 'a') < 26 || b >= 128 || (uint)(b - '0') < 10 || b == '_';
        if (letter) _word = (_word + b + 1) * 0x2F0B4C47;
        else if (_word != 0) { _lastWord = _word; _word = 0; }

        if (b == '\n') { _previousRow = _rowStart; _rowStart = _count; _field = 0; _fieldHash = 0; _column = 0; }
        else if (b is (byte)',' or (byte)'\t' or (byte)'|' or (byte)';') { _field++; _fieldHash = 0; _column = _count - _rowStart; }
        else _fieldHash = (_fieldHash + b + 1) * 0x3D4D51CB;

        if (_matchLength > 0) { _matchAt++; if (_matchLength < 65535) _matchLength++; }
        if (_count < MinMatch) return;
        uint h = (_c4 * 0x9E3779B1 ^ (_c8 & 0xFFFF) * 0x85EBCA6B) * 0xC2B2AE35 >> 12;
        if (_matchLength == 0)
        {
            _matchAt = _places[h];
            if (_matchAt > 0) while (_matchLength < 400 && _matchLength < _matchAt && _past[_matchAt - 1 - _matchLength] == _past[_count - 1 - _matchLength]) _matchLength++;
            if (_matchLength < MinMatch) _matchLength = 0;
        }
        _places[h] = _count;
    }

    /// <summary>1 バイトごとに、手がかりを作り直す。ここが、対象ごとの専用化の場所である。</summary>
    private void StartByte()
    {
        _expected = _matchLength > 0 ? _past[_matchAt] : 0;
        uint c4 = _c4;
        Span<uint> h = _hash;
        h[0] = 0;
        h[1] = c4 & 0xFF;
        h[2] = c4 & 0xFFFF;
        h[3] = c4 & 0xFFFFFF;
        h[4] = c4;
        h[5] = c4 * 0x2C1B3C6D ^ (_c8 & 0xFFFF) * 0x297A2D39;
        switch (_kind)
        {
            case ContentKind.Text:
                int above = _previousRow + _count - _rowStart;
                h[6] = _word * 0x1B873593 ^ c4 & 0xFF;
                h[7] = _word * 0x1B873593 ^ _lastWord * 0x19D699A5 ^ c4 & 0xFF;
                h[8] = (uint)(above < _rowStart ? _past[above] : 0) << 8 ^ (c4 & 0xFF) ^ (uint)Math.Min(_count - _rowStart, 255) << 16;
                break;
            case ContentKind.Table:
                // 表では、同じ列の 1 つ上の値が一番の手がかりになる。列の中の位置をそろえて比べる。
                int start = FieldAbove(), offset = _count - _rowStart - _column;
                uint up = start + offset < _rowStart && start >= 0 ? _past[start + offset] : 0u, next = start >= 0 && start + offset + 1 < _rowStart ? _past[start + offset + 1] : 0u;
                h[6] = (uint)_field * 0x1B873593 ^ _fieldHash;
                h[7] = (uint)_field * 0x1B873593 ^ up << 16 ^ next << 8 ^ c4 & 0xFF;
                h[8] = (uint)_field * 0x1B873593 ^ up << 8 ^ (uint)Math.Min(offset, 31) ^ (FieldSame(start, offset) ? 0x10000u : 0);
                break;
            default:
                // .NET や Windows の実行ファイルは、2・4 バイト単位の表と命令の並びが多い。
                h[6] = c4 & 0xFF00 | (uint)_count & 3;
                h[7] = c4 & 0xFF0000 ^ _c8 & 0xFF ^ ((uint)_count & 1) << 30;
                h[8] = c4 & 0xFFFF0000 ^ 0x5A;
                break;
        }
        for (int i = 0; i < Orders; i++) h[i] = BitOperations.RotateLeft((h[i] + (uint)i * 0x3C6EF372) * 0x9E3779B1, 15) * 0x85EBCA6B;
    }

    private int _aboveFor = -1, _aboveColumn, _aboveStart;

    /// <summary>1 つ上の行で、今と同じ番号の列が始まる場所。</summary>
    private int FieldAbove()
    {
        if (_aboveFor == _rowStart && _aboveColumn == _field) return _aboveStart;
        int from = _aboveFor == _rowStart && _aboveColumn == _field - 1 ? _aboveStart : _previousRow;
        int skip = _aboveFor == _rowStart && _aboveColumn == _field - 1 ? 1 : _field;
        while (skip > 0 && from >= 0 && from < _rowStart) if (_past[from++] is (byte)',' or (byte)'\t' or (byte)'|' or (byte)';') skip--;
        (_aboveFor, _aboveColumn) = (_rowStart, _field);
        return _aboveStart = skip == 0 && from >= 0 ? from : -1;
    }

    private bool FieldSame(int start, int length)
    {
        if (start < 0 || start + length > _rowStart) return false;
        return _past.AsSpan(start, length).SequenceEqual(_past.AsSpan(_rowStart + _column, length));
    }

    /// <summary>4 ビットごとに、1 つの 64 バイトの区画を選ぶ。先頭に目印を置き、違う手がかりなら捨てて使い直す。</summary>
    private void StartNibble()
    {
        for (int i = 0; i < Orders; i++)
        {
            uint h = _hash[i];
            if (_bits == 4) h = (h ^ (uint)_c0 * 0x9E3779B1) * 0xC2B2AE35;
            h ^= h >> 15;
            int mark = (int)(h * 0x27D4EB2F | 1), table = i << BucketBits << 4;
            int first = table + ((int)(h & (1 << BucketBits) - 1) << 4), second = first ^ 16, use;
            if (_slot[first] == mark) use = first;
            else if (_slot[second] == mark) use = second;
            else
            {
                use = (_slot[first + 1] & 255) <= (_slot[second + 1] & 255) ? first : second;
                new Span<int>(_slot + use, 16).Clear();
                _slot[use] = mark;
            }
            _bucket[i] = use;
            _at[i] = use + 1;
        }
    }

    private static int Dot(int[] x, int[] w, int at)
    {
        ref int a = ref MemoryMarshal.GetArrayDataReference(x), b = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(w), at);
        var sum = Vector256<int>.Zero;
        for (nuint i = 0; i < Inputs; i += 8) sum += Vector256.ShiftRightArithmetic(Vector256.LoadUnsafe(ref a, i) * Vector256.LoadUnsafe(ref b, i), 8);
        return Math.Clamp(Vector256.Sum(sum) >> 8, -2047, 2047);
    }

    private static void Learn(int[] x, int[] w, int at, int error)
    {
        ref int a = ref MemoryMarshal.GetArrayDataReference(x), b = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(w), at);
        var e = Vector256.Create(error);
        for (nuint i = 0; i < Inputs; i += 8)
        {
            var v = Vector256.LoadUnsafe(ref b, i) + Vector256.ShiftRightArithmetic(Vector256.LoadUnsafe(ref a, i) * e + Vector256.Create(1 << 15), 16);
            Vector256.Min(Vector256.Max(v, Vector256.Create(-(1 << 19))), Vector256.Create(1 << 19)).StoreUnsafe(ref b, i);
        }
    }

    // 16 ビットの確率 ⇔ 対数の目盛り(256 で e 倍)。表は、整数だけで作る。
    private static int Squash(int d)
    {
        ReadOnlySpan<int> t = [1, 2, 3, 6, 10, 16, 27, 45, 73, 120, 194, 310, 488, 747, 1101, 1546, 2047, 2549, 2994, 3348, 3607, 3785, 3901, 3975, 4022, 4050, 4068, 4079, 4085, 4089, 4092, 4093, 4094];
        d = Math.Clamp(d, -2047, 2047) + 2048;
        int i = d >> 7, r = d & 127;
        return (t[i] * (128 - r) + t[i + 1] * r) >> 3;      // 12 ビット × 128 >> 3 = 16 ビット
    }

    private static short[] MakeStretch()
    {
        var table = new short[4096];
        int p = 0;
        for (int d = -2047; d <= 2047; d++)
        {
            int v = Squash(d) >> 4;
            for (; p <= v; p++) table[p] = (short)d;
        }
        for (; p < 4096; p++) table[p] = 2047;
        return table;
    }
}
