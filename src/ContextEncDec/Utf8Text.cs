using System.Buffers;
using System.Text.Unicode;

namespace ContextEncDec;

/// <summary>文字列と UTF-8 のバイト列の間の変換。どちらの向きでも、正しくないものは置き換えずに断る。</summary>
internal static class Utf8Text
{
    /// <summary>1 つの文字列の、書くバイト数の上限。</summary>
    public const int MaxBytes = int.MaxValue / 4;

    /// <summary>UTF-8 に直す。対になっていないサロゲートを含むなら false。領域は、UTF-16 のまま入れる場合にも足りる大きさにする。</summary>
    public static bool TryEncode(string text, ref byte[] bytes, out int length)
    {
        if (text.Length > MaxBytes) TooLong();
        int needed = text.Length * 3;
        if (bytes.Length < needed) bytes = new byte[Math.Max(needed, (int)Math.Min(bytes.Length * 2L, Array.MaxLength))];
        if (Utf8.FromUtf16(text, bytes, out _, out length, replaceInvalidSequences: false) != OperationStatus.Done) return false;
        if (length > MaxBytes) TooLong();
        return true;
    }

    public static void TooLong() => throw new ArgumentException("文字列が長すぎます。");

    /// <summary>読んだバイト列を文字列に直す。UTF-8 として正しくなければ例外にする。</summary>
    public static string Decode(ReadOnlySpan<byte> bytes, ref char[] chars)
    {
        Grow(ref chars, bytes.Length);
        if (Utf8.ToUtf16(bytes, chars, out _, out int count, replaceInvalidSequences: false) != OperationStatus.Done) Throw.Corrupt("文字列が UTF-8 として正しくありません。");
        return new string(chars, 0, count);
    }

    public static void Grow(ref char[] chars, int length)
    {
        if (chars.Length < length) chars = new char[Math.Max(length, (int)Math.Min(chars.Length * 2L, Array.MaxLength))];
    }
}
