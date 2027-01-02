using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ContextEncDec.Archiver;

/// <summary>前に出た同じ並びを、二分木で探す。長さごとに、一番近い場所を返す。</summary>
internal sealed class MatchFinder(byte[] data, int depth)
{
    public const int MaxLength = 273;

    private const int HashBits = 20;

    private readonly int[] _near2 = new int[1 << 16], _near3 = new int[1 << 16], _root = new int[1 << HashBits];   // 位置 + 1。0 は「なし」
    private readonly int[] _sons = new int[2 * data.Length];
    private int _at;

    /// <summary>今の位置の候補を (長さ, 距離 − 1) の組で入れ、1 つ進む。長さは必ず増える順。</summary>
    public int Next(Span<(int Length, int Distance)> found) => Step(found, true);

    public void Skip(int count) { while (count-- > 0) Step(default, false); }

    private int Step(Span<(int Length, int Distance)> found, bool want)
    {
        int at = _at++, limit = Math.Min(MaxLength, data.Length - at), count = 0, best = 1;
        if (limit < 4) return 0;
        ref byte d = ref MemoryMarshal.GetArrayDataReference(data);
        uint four = Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref d, at));
        uint h2 = four & 0xFFFF, h3 = (four << 8) * 0x9E3779B1 >> 16, h4 = four * 0x9E3779B1 >> 32 - HashBits;
        int p2 = _near2[h2] - 1, p3 = _near3[h3] - 1, node = _root[h4] - 1;
        _near2[h2] = _near3[h3] = _root[h4] = at + 1;
        if (want)
        {
            if (p2 >= 0) { best = Length(ref d, p2, at, 0, limit); found[count++] = (best, at - p2 - 1); }
            if (p3 >= 0 && p3 != p2)
            {
                int n = Length(ref d, p3, at, 0, limit);
                if (n > best && n >= 3) { best = n; found[count++] = (n, at - p3 - 1); }
            }
        }

        int left = at * 2 + 1, right = at * 2, leftLength = 0, rightLength = 0;
        for (int i = depth; ; i--)
        {
            if (node < 0 || i == 0) { _sons[left] = _sons[right] = 0; return count; }
            int n = Length(ref d, node, at, Math.Min(leftLength, rightLength), limit);
            if (want && n > best) { best = n; found[count++] = (n, at - node - 1); }
            if (n == limit)
            {
                _sons[right] = _sons[node * 2];
                _sons[left] = _sons[node * 2 + 1];
                return count;
            }
            if (Unsafe.Add(ref d, node + n) < Unsafe.Add(ref d, at + n)) { _sons[right] = node + 1; right = node * 2 + 1; node = _sons[right] - 1; rightLength = n; }
            else { _sons[left] = node + 1; left = node * 2; node = _sons[left] - 1; leftLength = n; }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Length(ref byte d, int a, int b, int n, int limit)
    {
        while (n + 8 <= limit)
        {
            ulong x = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref d, a + n)) ^ Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref d, b + n));
            if (x != 0) return n + (System.Numerics.BitOperations.TrailingZeroCount(x) >> 3);
            n += 8;
        }
        while (n < limit && Unsafe.Add(ref d, a + n) == Unsafe.Add(ref d, b + n)) n++;
        return n;
    }
}
