using System.Runtime.CompilerServices;

namespace ContextEncDec;

/// <summary>
/// 文字列の中身を 1 バイトずつ、直前の 1 バイトを文脈にして書く(仕様書 5.2 節の手順 4 と、繰返し予想)。
/// <see cref="TextModel"/> と <see cref="SortedTextModel"/> が、それぞれ 1 個ずつ持つ。
/// </summary>
internal sealed class ByteCoding
{
    public const int HitContexts = 32;

    private const int MaxPast = 1_048_576;

    private readonly ContextModel _owner;
    private readonly int _high, _low;                    // 上位 4 ビット、下位 4 ビットの表の先頭
    private readonly FlagModel _hit;
    private readonly bool _repeats;

    // 繰返し予想。過去のバイトは 1 番から並べ、0 番を「なし」とする。
    // 場所の表には、_epoch を足した位置を入れる。_epoch をずらすだけで、前に入れた位置がすべて「なし」になる。
    private byte[] _past = [];
    private readonly int[] _places = [];
    private int _pastCount = 1, _epoch;

    public ByteCoding(ContextModel owner, int high, int low, FlagModel hit, bool repeats)
    {
        _owner = owner; _high = high; _low = low; _hit = hit; _repeats = repeats;
        if (repeats) { _past = new byte[1024]; _places = new int[65536]; }
    }

    /// <summary>広がった領域の大きさ。</summary>
    public long WorkBytes => _past.Length;

    /// <summary>
    /// <paramref name="bytes"/> の <paramref name="from"/> 番目から <paramref name="length"/> 番目の前までを書く。
    /// その前にあるバイトは、もう両側が知っているものとして、最初の文脈に使う。復号では、足りなければ広げる。
    /// </summary>
    public void Code<TC>(ref TC c, ref byte[] bytes, int from, int length) where TC : struct, IContextCoder, allows ref struct
    {
        if (_repeats) CodeWithRepeats(ref c, ref bytes, from, length); else CodePlain(ref c, ref bytes, from, length);
    }

    private void CodePlain<TC>(ref TC c, ref byte[] store, int from, int length) where TC : struct, IContextCoder, allows ref struct
    {
        byte[] bytes = store;
        int previous = from > 0 ? bytes[from - 1] : 0;
        for (int i = from; i < length; i++)
        {
            if (TC.IsDecoding && i == bytes.Length) { Array.Resize(ref store, i * 2); bytes = store; }     // 書かれた長さを信用せず、読めた分だけ広げる
            previous = CodeByte(ref c, bytes[i], previous);
            bytes[i] = (byte)previous;
        }
    }

    private void CodeWithRepeats<TC>(ref TC c, ref byte[] store, int from, int length) where TC : struct, IContextCoder, allows ref struct
    {
        if (_pastCount > MaxPast) Forget();
        byte[] bytes = store;
        int previous = from > 0 ? bytes[from - 1] : 0, guessAt = 0, run = 0;
        uint hash = 0;                                                                      // 直前の 4 バイト
        for (int i = Math.Max(0, from - 4); i < from; i++) hash = hash << 8 | bytes[i];
        for (int i = from; i < length; i++)
        {
            if (TC.IsDecoding && i == bytes.Length) { Array.Resize(ref store, i * 2); bytes = store; }
            if (_pastCount == _past.Length) Array.Resize(ref _past, _past.Length * 2);

            uint place = hash * 2654435761u >> 16;
            if (guessAt == 0) { guessAt = Math.Max(0, _places[place] - _epoch); run = 0; }
            _places[place] = _epoch + _pastCount;

            int b = bytes[i];
            bool hit = false;
            if (guessAt != 0)
            {
                byte guess = _past[guessAt];
                hit = _hit.Code(ref c, b == guess, Math.Min(run, HitContexts - 1));
                if (hit) { b = guess; guessAt++; run++; } else { guessAt = 0; run = 0; }
            }
            if (!hit) b = CodeByte(ref c, b, previous);

            bytes[i] = _past[_pastCount++] = (byte)b;
            previous = b;
            hash = hash << 8 | (uint)b;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int CodeByte<TC>(ref TC c, int value, int previous) where TC : struct, IContextCoder, allows ref struct
    {
        int high = c.Symbol(value >> 4, ref _owner.SymbolTable(_high + previous));
        return high << 4 | c.Symbol(value & 15, ref _owner.SymbolTable(_low + previous * 16 + high));
    }

    public void Reset() { if (_repeats) Forget(); }

    private void Forget()
    {
        _epoch += _pastCount;                            // 1 回に増えるのは MaxPast + Utf8Text.MaxBytes までなので、あふれない
        _pastCount = 1;
        if (_epoch <= 1 << 30) return;
        Array.Clear(_places);
        _epoch = 0;
    }
}
