using System.Diagnostics.CodeAnalysis;

namespace ContextEncDec;

/// <summary>
/// 例外の出し方をそろえる。書くときは呼んだ側の間違いなので引数の例外、読むときは壊れた入力とみなして
/// <see cref="InvalidDataException"/> にする。よく通る処理を短く保つため、例外を作る部分をここへ分けている。
/// </summary>
internal static class Throw
{
    [DoesNotReturn]
    public static void Truncated() => throw new InvalidDataException("圧縮データが途中で切れています。");

    [DoesNotReturn]
    public static void TooLarge() => throw new InvalidDataException("復号後の大きさが上限を超えます。");

    [DoesNotReturn]
    public static void TooDeep(bool decoding) => throw (decoding
        ? new InvalidDataException("入れ子が深すぎます。")
        : new InvalidOperationException("入れ子が深すぎます。"));

    [DoesNotReturn]
    public static void Corrupt(string message) => throw new InvalidDataException(message);

    [DoesNotReturn]
    public static void Context(bool decoding, int context, int contexts)
    {
        string message = $"文脈番号 {context} が範囲外です({contexts} 未満の、0 以上の番号にしてください)。";
        throw (decoding ? new InvalidDataException(message) : new ArgumentOutOfRangeException(nameof(context), message));
    }

    [DoesNotReturn]
    public static void Symbol(bool decoding, int value, int symbols)
    {
        string message = $"種類の番号 {value} が範囲外です({symbols} 種類)。";
        throw (decoding ? new InvalidDataException(message) : new ArgumentOutOfRangeException(nameof(value), message));
    }

    [DoesNotReturn]
    public static void Number(bool decoding, int value, int count)
    {
        string message = decoding ? $"番号が範囲外です(件数 {count})。" : $"番号 {value} が範囲外です(件数 {count})。";
        throw (decoding ? new InvalidDataException(message) : new ArgumentOutOfRangeException(nameof(value), message));
    }

    [DoesNotReturn]
    public static void BadKey(bool decoding) => throw (decoding
        ? new InvalidDataException("キーが null です。")
        : new ArgumentNullException("key", "番号表のキーは null にできません。"));

    /// <summary>使う順番の間違い。読むときは、壊れた入力でも起こり得る。</summary>
    [DoesNotReturn]
    public static void BadUse(bool decoding, string message) =>
        throw (decoding ? new InvalidDataException(message) : new InvalidOperationException(message));

    [DoesNotReturn]
    public static void BadCall(bool decoding, string message) =>
        throw (decoding ? new InvalidDataException(message) : new ArgumentOutOfRangeException(null, message));
}
