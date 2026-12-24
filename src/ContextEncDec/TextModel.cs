using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Text.Unicode;

namespace ContextEncDec;

/// <summary>
/// 文字列の書き方(仕様書 5.2 節)。前に出た文字列は番号で、初めての文字列は 1 バイトずつ、直前の 1 バイトを文脈にして書く。
/// <c>Text</c> で宣言する。
/// </summary>
public sealed class TextModel : IResettable
{
    internal const int HitContexts = 32;

    private const int KnownKind = 0, Utf8Kind = 1, Utf16Kind = 2, NullKind = 3;
    private const int MaxWords = 65536, MaxWordChars = 4_194_304;
    private const int MaxPast = 1_048_576;
    private const int MaxBytes = int.MaxValue / 4;       // 1 つの文字列の、書くバイト数の上限

    private readonly ContextModel _owner;
    private readonly SymbolModel _kind;
    private readonly IntModel _back, _length;            // 登録済みの番号、バイト数
    private readonly int _high, _low;                    // 上位 4 ビット、下位 4 ビットの表の先頭
    private readonly FlagModel _hit;
    private readonly bool _repeats;

    // 登録済みの文字列
    private readonly Dictionary<string, int> _numbers = [];
    private readonly List<string> _words = [];
    private long _wordChars;

    // 作業用の領域
    private byte[] _bytes = new byte[64];
    private char[] _chars = new char[64];

    // 繰返し予想。過去のバイトは 1 番から並べ、0 番を「なし」とする。
    // 場所の表には、_epoch を足した位置を入れる。_epoch をずらすだけで、前に入れた位置がすべて「なし」になる。
    private byte[] _past = [];
    private readonly int[] _places = [];
    private int _pastCount = 1, _epoch;

    internal TextModel(ContextModel owner, SymbolModel kind, IntModel back, IntModel length, int high, int low, FlagModel hit, bool repeats)
    {
        _owner = owner; _kind = kind; _back = back; _length = length; _high = high; _low = low; _hit = hit; _repeats = repeats;
        if (repeats) { _past = new byte[1024]; _places = new int[65536]; }
    }

    /// <summary>null でない文字列を書く。null は例外にする。</summary>
    public string Code<TC>(ref TC c, string value, int context = 0) where TC : struct, IContextCoder, allows ref struct
    {
        if (!TC.IsDecoding && value is null) throw new ArgumentNullException(nameof(value), "null があり得る項目では CodeOrNull を使ってください。");
        string? result = CodeOrNull(ref c, value, context);
        if (result is null) Throw.Corrupt("null にならない文字列が null です。");
        return result;
    }

    /// <summary>null があり得る文字列を書く。</summary>
    public string? CodeOrNull<TC>(ref TC c, string? value, int context = 0) where TC : struct, IContextCoder, allows ref struct
    {
        int kind = 0, number = 0, length = 0;
        if (!TC.IsDecoding)
        {
            if (value is null) kind = NullKind;
            else if (_numbers.TryGetValue(value, out number)) kind = KnownKind;
            else kind = ToBytes(value, out length);
        }

        kind = _kind.Code(ref c, kind, context);
        if (kind == NullKind) return null;
        if (kind == KnownKind)
        {
            ulong back = _back.Code(ref c, TC.IsDecoding ? 0 : (ulong)(_words.Count - 1 - number), context);     // 0 が、最後に登録した文字列
            if (back >= (ulong)_words.Count) Throw.Corrupt("文字列の番号が範囲外です。");
            return _words[_words.Count - 1 - (int)back];
        }

        ulong declared = _length.Code(ref c, (ulong)length);
        if (declared > MaxBytes) Throw.Corrupt("文字列が長すぎます。");
        length = (int)declared;
        c.ReserveBytes(length * 2L + 24);
        if (_repeats) CodeBytesWithRepeats(ref c, length); else CodeBytes(ref c, length);

        string text = TC.IsDecoding ? ToText(kind, length) : value!;
        if (TC.IsDecoding && _numbers.ContainsKey(text)) Throw.Corrupt("登録済みの文字列が、もう一度書かれています。");
        if (_words.Count >= MaxWords || _wordChars > MaxWordChars) ForgetWords();
        _numbers.Add(text, _words.Count);
        _words.Add(text);
        _wordChars += text.Length;
        return text;
    }

    private void CodeBytes<TC>(ref TC c, int length) where TC : struct, IContextCoder, allows ref struct
    {
        int previous = 0;
        for (int i = 0; i < length; i++)
        {
            if (TC.IsDecoding && i == _bytes.Length) Array.Resize(ref _bytes, i * 2);       // 書かれた長さを信用せず、読めた分だけ広げる
            previous = CodeByte(ref c, _bytes[i], previous);
            _bytes[i] = (byte)previous;
        }
    }

    private void CodeBytesWithRepeats<TC>(ref TC c, int length) where TC : struct, IContextCoder, allows ref struct
    {
        if (_pastCount > MaxPast) ForgetPast();
        int previous = 0, guessAt = 0, run = 0;
        uint hash = 0;                                                                      // 直前の 4 バイト
        for (int i = 0; i < length; i++)
        {
            if (TC.IsDecoding && i == _bytes.Length) Array.Resize(ref _bytes, i * 2);
            if (_pastCount == _past.Length) Array.Resize(ref _past, _past.Length * 2);

            uint place = hash * 2654435761u >> 16;
            if (guessAt == 0) { guessAt = Math.Max(0, _places[place] - _epoch); run = 0; }
            _places[place] = _epoch + _pastCount;

            int b = _bytes[i];
            bool hit = false;
            if (guessAt != 0)
            {
                byte guess = _past[guessAt];
                hit = _hit.Code(ref c, b == guess, Math.Min(run, HitContexts - 1));
                if (hit) { b = guess; guessAt++; run++; } else { guessAt = 0; run = 0; }
            }
            if (!hit) b = CodeByte(ref c, b, previous);

            _bytes[i] = _past[_pastCount++] = (byte)b;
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

    /// <summary>書くバイト列を作業用の領域に作り、種別を返す。</summary>
    private int ToBytes(string text, out int length)
    {
        if (text.Length <= MaxBytes)
        {
            int needed = text.Length * 3;                                                   // UTF-8 でも UTF-16 でも、これで足りる
            if (_bytes.Length < needed) _bytes = new byte[Math.Max(needed, (int)Math.Min(_bytes.Length * 2L, Array.MaxLength))];
            int kind = Utf8Kind;
            if (Utf8.FromUtf16(text, _bytes, out _, out length, replaceInvalidSequences: false) != OperationStatus.Done)
            {
                kind = Utf16Kind;                                                           // 対になっていないサロゲートを含む
                length = text.Length * 2;
                for (int i = 0; i < text.Length; i++) BinaryPrimitives.WriteUInt16LittleEndian(_bytes.AsSpan(i * 2), text[i]);
            }
            if (length <= MaxBytes) return kind;
        }
        throw new ArgumentException("文字列が長すぎます。", nameof(text));
    }

    private string ToText(int kind, int length)
    {
        var bytes = _bytes.AsSpan(0, length);
        if (kind == Utf16Kind)
        {
            if (length % 2 != 0) Throw.Corrupt("文字列の長さが合いません。");
            GrowChars(length / 2);
            for (int i = 0; i < length / 2; i++) _chars[i] = (char)BinaryPrimitives.ReadUInt16LittleEndian(bytes[(i * 2)..]);
            return new string(_chars, 0, length / 2);
        }
        GrowChars(length);
        if (Utf8.ToUtf16(bytes, _chars, out _, out int chars, replaceInvalidSequences: false) != OperationStatus.Done) Throw.Corrupt("文字列が UTF-8 として正しくありません。");
        return new string(_chars, 0, chars);
    }

    private void GrowChars(int length)
    {
        if (_chars.Length < length) _chars = new char[Math.Max(length, (int)Math.Min(_chars.Length * 2L, Array.MaxLength))];
    }

    void IResettable.Reset()
    {
        ForgetWords();
        if (_repeats) ForgetPast();
    }

    private void ForgetWords()
    {
        _numbers.Clear();
        _words.Clear();
        _wordChars = 0;
    }

    private void ForgetPast()
    {
        _epoch += _pastCount;                            // 1 回に増えるのは MaxPast + MaxBytes までなので、あふれない
        _pastCount = 1;
        if (_epoch <= 1 << 30) return;
        Array.Clear(_places);
        _epoch = 0;
    }
}
