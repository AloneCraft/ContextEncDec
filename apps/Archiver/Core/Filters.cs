using System.Buffers.Binary;

namespace ContextEncDec.Archiver;

/// <summary>縮める前の並べ替え。どちらも元に戻せ、戻すのは速い。</summary>
internal static class Filters
{
    private const int Columns = 64;
    private static ReadOnlySpan<byte> Marks => ",\t;|\n"u8;

    /// <summary>表を列ごとに集める。同じ列の値は似ているので、隣に置くと縮む。</summary>
    public static byte[] SplitColumns(byte[] data)
    {
        var sizes = new int[Columns];
        for (int at = 0, column = 0; at < data.Length;) { int n = Field(data, at); sizes[column] += n; at += n; column = After(data[at - 1], column); }
        var result = new byte[Columns * 4 + data.Length];
        var to = new int[Columns];
        for (int i = 0, sum = Columns * 4; i < Columns; i++) { BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(i * 4), sizes[i]); to[i] = sum; sum += sizes[i]; }
        for (int at = 0, column = 0; at < data.Length;)
        {
            int n = Field(data, at);
            data.AsSpan(at, n).CopyTo(result.AsSpan(to[column]));
            to[column] += n;
            at += n;
            column = After(data[at - 1], column);
        }
        return result;
    }

    public static byte[] JoinColumns(byte[] data)
    {
        if (data.Length < Columns * 4) throw new InvalidDataException("列の大きさがありません。");
        var from = new int[Columns];
        var end = new int[Columns];
        long sum = Columns * 4;
        for (int i = 0; i < Columns; i++)
        {
            int n = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(i * 4));
            if (n < 0 || sum + n > data.Length) throw new InvalidDataException("列の大きさが正しくありません。");
            from[i] = (int)sum;
            end[i] = (int)(sum += n);
        }
        if (sum != data.Length) throw new InvalidDataException("列の大きさが正しくありません。");
        var result = new byte[data.Length - Columns * 4];
        for (int at = 0, column = 0; at < result.Length;)
        {
            var rest = data.AsSpan(from[column], end[column] - from[column]);
            if (rest.IsEmpty) throw new InvalidDataException("列の中身が足りません。");
            int n = rest.IndexOfAny(Marks) + 1;
            if (n == 0) n = rest.Length;
            rest[..n].CopyTo(result.AsSpan(at));
            from[column] += n;
            at += n;
            column = After(result[at - 1], column);
        }
        return result;
    }

    private static int Field(byte[] data, int at) { int n = data.AsSpan(at).IndexOfAny(Marks) + 1; return n == 0 ? data.Length - at : n; }

    private static int After(byte mark, int column) => mark == '\n' ? 0 : Math.Min(column + 1, Columns - 1);

    /// <summary>
    /// x86・x64 の命令から、呼び出し先の 4 バイトを抜き出して後ろに集める。飛び先までの差は、塊の中の場所に直す。
    /// 同じ関数を呼ぶ命令が同じ並びになり、残りの命令も、途切れずに並ぶ。
    /// </summary>
    public static byte[] SplitCalls(byte[] data)
    {
        int calls = 0;
        for (int i = 0; i < data.Length; i++) if (IsCall(data, i, data[i], data.Length)) { calls++; i += 4; }
        var result = new byte[4 + data.Length];
        BinaryPrimitives.WriteInt32LittleEndian(result, calls);
        int main = 4, side = result.Length - calls * 4;
        for (int i = 0; i < data.Length; i++)
        {
            result[main++] = data[i];
            if (!IsCall(data, i, data[i], data.Length)) continue;
            int value = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(i + 1));
            BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(side), unchecked(value + i));
            side += 4;
            i += 4;
        }
        return result;
    }

    public static byte[] JoinCalls(byte[] data)
    {
        int calls = data.Length < 4 ? -1 : BinaryPrimitives.ReadInt32LittleEndian(data);
        if (calls < 0 || calls > (data.Length - 4) / 5) throw new InvalidDataException("呼び出しの数が正しくありません。");
        var result = new byte[data.Length - 4];
        int main = 4, side = data.Length - calls * 4, end = side;
        for (int i = 0; i < result.Length; i++)
        {
            if (main == end) throw new InvalidDataException("命令の中身が足りません。");
            result[i] = data[main++];
            if (!IsCall(result, i, result[i], result.Length)) continue;
            if (side == data.Length) throw new InvalidDataException("呼び出し先が足りません。");
            BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(i + 1), unchecked(BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(side)) - i));
            side += 4;
            i += 4;
        }
        return main == end && side == data.Length ? result : throw new InvalidDataException("命令の中身が余っています。");
    }

    /// <summary>読む側も同じ判断ができるよう、<paramref name="at"/> より後ろは見ない。</summary>
    private static bool IsCall(byte[] data, int at, byte value, int length)
    {
        if (at + 5 > length) return false;
        if ((value & 0xFE) == 0xE8) return true;                                                   // call と jmp
        if (at < 2) return false;
        byte before = data[at - 1];
        return (value & 0xF0) == 0x80 && before == 0x0F                                            // 条件つきの jmp
            || (value & 0xC7) == 0x05 && before is (0x8B or 0x8D or 0x89) && (data[at - 2] & 0xF8) == 0x48;   // x64 の、今の場所から測る読み書き
    }
}
