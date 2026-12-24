using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace ContextEncDec;

/// <summary>
/// 文字列の書き方(仕様書 5.2 節)。前に出た文字列は番号で、初めての文字列は 1 バイトずつ、直前の 1 バイトを文脈にして書く。
/// <c>Text</c> で宣言する。
/// </summary>
public sealed class TextModel : IResettable
{
    private const int KnownKind = 0, Utf8Kind = 1, Utf16Kind = 2, NullKind = 3;
    private const int MaxWords = 65536, MaxWordChars = 4_194_304, MaxFixed = 4096;

    private readonly SymbolModel _kind;
    private readonly IntModel _back, _length;            // 登録済みの番号、バイト数
    private readonly ByteCoding _content;

    // 登録済みの文字列。先頭の _fixed 個は事前学習で決めたもので、忘れない。
    private readonly Dictionary<string, int> _numbers = [];
    private readonly List<string> _words = [];
    private int _fixed;
    private long _wordChars;                             // 固定の文字列は数えない
    private Dictionary<string, int>? _uses;              // 文字列の出た回数。事前学習の見本を数えるときだけ使う

    // 作業用の領域
    private byte[] _bytes = new byte[64];
    private char[] _chars = new char[64];

    internal TextModel(SymbolModel kind, IntModel back, IntModel length, ByteCoding content)
    {
        _kind = kind; _back = back; _length = length; _content = content;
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
            if (_uses is not null && value is not null) CollectionsMarshal.GetValueRefOrAddDefault(_uses, value, out _)++;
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
        if (declared > Utf8Text.MaxBytes) Throw.Corrupt("文字列が長すぎます。");
        length = (int)declared;
        c.ReserveBytes(length * 2L + 24);
        _content.Code(ref c, ref _bytes, 0, length);

        string text = TC.IsDecoding ? ToText(kind, length) : value!;
        if (TC.IsDecoding && _numbers.ContainsKey(text)) Throw.Corrupt("登録済みの文字列が、もう一度書かれています。");
        if (_words.Count - _fixed >= MaxWords || _wordChars > MaxWordChars) ForgetWords();
        _numbers.Add(text, _words.Count);
        _words.Add(text);
        _wordChars += text.Length;
        return text;
    }

    /// <summary>書くバイト列を作業用の領域に作り、種別を返す。</summary>
    private int ToBytes(string text, out int length)
    {
        if (Utf8Text.TryEncode(text, ref _bytes, out length)) return Utf8Kind;
        length = text.Length * 2;                                                           // 対になっていないサロゲートを含む
        if (length > Utf8Text.MaxBytes) Utf8Text.TooLong();
        for (int i = 0; i < text.Length; i++) BinaryPrimitives.WriteUInt16LittleEndian(_bytes.AsSpan(i * 2), text[i]);
        return Utf16Kind;
    }

    private string ToText(int kind, int length)
    {
        var bytes = _bytes.AsSpan(0, length);
        if (kind == Utf8Kind) return Utf8Text.Decode(bytes, ref _chars);
        if (length % 2 != 0) Throw.Corrupt("文字列の長さが合いません。");
        Utf8Text.Grow(ref _chars, length / 2);
        for (int i = 0; i < length / 2; i++) _chars[i] = (char)BinaryPrimitives.ReadUInt16LittleEndian(bytes[(i * 2)..]);
        return new string(_chars, 0, length / 2);
    }

    // ---- 事前学習 ----

    /// <summary>固定の文字列。番号の小さい順ではなく、登録した順(よく出るものほど後ろ)。</summary>
    internal string[] Fixed => [.. CollectionsMarshal.AsSpan(_words)[.._fixed]];

    /// <summary>固定の文字列を入れ替え、覚えた文字列は忘れる。</summary>
    internal void SetFixed(string[] words)
    {
        _numbers.Clear();
        _words.Clear();
        foreach (string word in words)
        {
            _numbers.Add(word, _words.Count);
            _words.Add(word);
        }
        _fixed = words.Length;
        _wordChars = 0;
    }

    /// <summary>文字列の出た回数を数え始めるか、終える。</summary>
    internal void CountUses(bool on) => _uses = on ? [] : null;

    /// <summary>数えた中から、固定の文字列を選ぶ。回数が同じなら文字の番号の順に並べ、同じ見本から同じファイルができるようにする。</summary>
    internal string[] ChooseFixed(int minimumCount) =>
        [.. _uses!.Where(use => use.Value >= minimumCount && Utf8Text.TryEncode(use.Key, ref _bytes, out _))
            .OrderBy(use => use.Value).ThenBy(use => use.Key, StringComparer.Ordinal).TakeLast(MaxFixed).Select(use => use.Key)];

    // 登録した文字列そのものも、次に使うまで持ち続けるので数える。
    long IResettable.WorkBytes => _bytes.Length + _chars.Length * 2L + _content.WorkBytes + _words.Capacity * 8L + _numbers.Capacity * 28L + _wordChars * 2;

    void IResettable.Reset()
    {
        ForgetWords();
        _content.Reset();
    }

    private void ForgetWords()
    {
        if (_fixed == 0)
        {
            _numbers.Clear();
            _words.Clear();
        }
        else
        {
            for (int i = _fixed; i < _words.Count; i++) _numbers.Remove(_words[i]);
            _words.RemoveRange(_fixed, _words.Count - _fixed);
        }
        _wordChars = 0;
    }
}
