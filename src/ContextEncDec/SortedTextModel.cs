namespace ContextEncDec;

/// <summary>
/// 小さい順に並んだ文字列の書き方(仕様書 5.5 節)。前の値と共通する先頭を省く。<c>SortedText</c> で宣言する。
/// 順番は調べない。UTF-8 のバイト列の順に並んでいるかは、一覧を読む側が確かめる。
/// </summary>
public sealed class SortedTextModel : IResettable
{
    private readonly IntModel _shared, _rest;            // 共通する先頭のバイト数、残りのバイト数
    private readonly ByteCoding _content;

    private byte[] _previous = new byte[64], _next = new byte[64];
    private char[] _chars = new char[64];
    private int _previousLength;

    internal SortedTextModel(IntModel shared, IntModel rest, ByteCoding content) { _shared = shared; _rest = rest; _content = content; }

    /// <summary>文字列を書く。UTF-8 に直せない文字列は例外にする。</summary>
    public string Code<TC>(ref TC c, string value) where TC : struct, IContextCoder, allows ref struct
    {
        int shared = 0, length = 0;
        if (!TC.IsDecoding)
        {
            ArgumentNullException.ThrowIfNull(value);
            if (!Utf8Text.TryEncode(value, ref _next, out length)) throw new ArgumentException("UTF-8 に直せない文字列は、SortedText では書けません。Text を使ってください。", nameof(value));
            shared = _previous.AsSpan(0, _previousLength).CommonPrefixLength(_next.AsSpan(0, length));
        }

        ulong declaredShared = _shared.Code(ref c, (ulong)shared);
        if (declaredShared > (ulong)_previousLength) Throw.Corrupt("共通する先頭が、前の文字列より長くなっています。");
        ulong declaredRest = _rest.Code(ref c, (ulong)(length - shared));
        if (declaredRest > Utf8Text.MaxBytes - declaredShared) Throw.Corrupt("文字列が長すぎます。");
        shared = (int)declaredShared;
        length = shared + (int)declaredRest;
        c.ReserveBytes(length * 2L + 24);                // 短い入力から長い文字列を作れるので、共通する先頭も数える

        if (!TC.IsDecoding) (_previous, _next) = (_next, _previous);
        _content.Code(ref c, ref _previous, shared, length);          // 復号では、共通する先頭がもう入っている
        _previousLength = length;
        return TC.IsDecoding ? Utf8Text.Decode(_previous.AsSpan(0, length), ref _chars) : value;
    }

    long IResettable.WorkBytes => _previous.Length + _next.Length + _chars.Length * 2L + _content.WorkBytes;

    void IResettable.Reset()
    {
        _previousLength = 0;
        _content.Reset();
    }
}
