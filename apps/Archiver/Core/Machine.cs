using System.Buffers.Binary;

namespace ContextEncDec.Archiver;

/// <summary>実行ファイルの先頭から、x86・x64 の命令が主に入っているかを見分ける。</summary>
internal static class Machine
{
    /// <summary>
    /// 命令の番地をそろえる縮め方が効くなら true。.NET の中間言語だけの DLL や Arm64 では、3〜5% 大きくなるので false。
    /// 間違えても、大きさが少し変わるだけで、中身は正しく戻る。
    /// </summary>
    public static bool IsX86(ReadOnlySpan<byte> head)
    {
        if (head.StartsWith("\x7f"u8 + "ELF"u8)) return head.Length >= 20 && U16(head, 18) is 3 or 62;
        if (!head.StartsWith("MZ"u8) || head.Length < 64) return false;
        long pe = U32(head, 60);
        if (pe + 24 + 112 + 16 * 8 > head.Length || U32(head, (int)pe) != 0x4550) return false;
        int at = (int)pe, optional = at + 24;
        int machine = U16(head, at + 4);
        if (machine is not (0x14C or 0x8664 or 0x14C ^ 0x7B79 or 0x8664 ^ 0x7B79)) return false;     // 後ろの 2 つは、Linux 用に命令へ直した .NET の DLL

        // .NET の情報があり、命令に直した部分がなければ、中間言語だけである。
        int directories = optional + (U16(head, optional) == 0x20B ? 112 : 96);
        long net = U32(head, directories + 14 * 8);
        if (net == 0) return true;
        int sections = optional + U16(head, at + 20), count = U16(head, at + 6);
        for (int i = 0; i < count && sections + 40 * (i + 1) <= head.Length; i++)
        {
            int s = sections + 40 * i;
            long start = U32(head, s + 12), file = U32(head, s + 20) + net - start;
            if (net < start || net >= start + U32(head, s + 16)) continue;
            return file + 72 > head.Length || U32(head, (int)file + 64) != 0;
        }
        return true;
    }

    private static int U16(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt16LittleEndian(b[at..]);

    private static uint U32(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b[at..]);
}
