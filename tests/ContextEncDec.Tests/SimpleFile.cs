using System.Security.Cryptography;
using System.Text;

namespace ContextEncDec.Tests;

/// <summary>仕様書 8.3、8.4 節の文章から、別に書いた指紋と Stream の形式。本体と同じバイト列になるかを確かめる手本。</summary>
internal static class SimpleFile
{
    /// <summary>宣言 1 つ分の表。Cdf は記号の種類の数の列、Bits は BitModel の数。</summary>
    private static (List<int> Cdf, int Bits) Tables(ModelSpec s)
    {
        List<int> cdf = [];
        int bits = 0, c = s.Contexts;
        void Add(int count, int kinds) => cdf.AddRange(Enumerable.Repeat(kinds, count));
        void Integer(int contexts)
        {
            Add(contexts * 5, 16);
            Add(1, 1);                                             // けた数 0
            for (int digits = 1; digits <= 64; digits++) Add(1, digits switch { 1 => 1, 2 => 2, 3 => 4, 4 => 8, _ => 16 });
        }
        void Number()
        {
            switch (s.Style)
            {
                case NumberStyle.Runs: Add(c * 3, 3); bits += c * (int)Math.Pow(2, s.LearnedBits); break;
                case NumberStyle.Frequent: bits += c * (int)Math.Pow(2, s.LearnedBits); break;
                case NumberStyle.Ascending: Integer(c * 3); break;
                case NumberStyle.Follow: bits += 48 + (int)Math.Pow(2, s.LearnedBits); break;
            }
        }
        switch (s.Kind)
        {
            case 'y' when s.Symbols <= 16: Add(c, s.Symbols); break;
            case 'y': Add(c, (int)Math.Ceiling(s.Symbols / 16.0)); Add(c * 16, 16); break;
            case 'f': bits = c; break;
            case 'i': Integer(c); break;
            case 't': Add(c, 4); Integer(c); Integer(1); Add(256, 16); Add(4096, 16); bits = s.Repeats ? 32 : 0; break;
            case 'n': Number(); break;
            case 'c': Integer(1); bits = 1; break;
            case 'o': Integer(1); Integer(1); Add(256, 16); Add(4096, 16); bits = s.Repeats ? 32 : 0; break;
            case 'p': Integer(1); bits = c; Number(); break;
        }
        return (cdf, bits);
    }

    /// <summary>指紋の元になるバイト列。子の分は、呼ぶ側が続けて足す。</summary>
    public static byte[] Shape(byte plan, params ModelSpec[] specs)
    {
        var tables = specs.Select(Tables).ToList();
        int[] cdf = [.. tables.SelectMany(t => t.Cdf)];
        int bits = tables.Sum(t => t.Bits);
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write(plan); w.Write((byte)0); w.Write((byte)0); w.Write((byte)0);
        w.Write(cdf.Length); w.Write(bits);
        foreach (int kinds in cdf)
        {
            for (int i = 0; i < 15; i++) w.Write((ushort)(i + 1 >= kinds ? 32768 : (i + 1) * 32768 / kinds));
            w.Write((ushort)0);
        }
        for (int i = 0; i < bits; i++) { w.Write((ushort)32768); w.Write((ushort)0); }
        w.Flush();
        return stream.ToArray();
    }

    public static ulong Fingerprint(params byte[][] shapes) => BitConverter.ToUInt64(SHA256.HashData(shapes.SelectMany(s => s).ToArray()));

    /// <summary>CRC32C を 1 ビットずつ計算する。</summary>
    public static uint Crc(uint crc, IEnumerable<byte> bytes)
    {
        foreach (byte b in bytes)
        {
            crc ^= b;
            for (int i = 0; i < 8; i++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0x82F63B78 : crc >> 1;
        }
        return crc;
    }

    /// <summary>塊の本体を、見出しと終わりの印で包む。</summary>
    public static byte[] Wrap(byte plan, ulong fingerprint, bool independent, IEnumerable<(int Items, byte[] Body)> blocks)
    {
        List<byte> all = [.. Encoding.ASCII.GetBytes("CXD1"), 1, (byte)(independent ? 3 : 1), plan, 0, .. BitConverter.GetBytes(fingerprint)];
        uint crc = (uint)(fingerprint % (1UL << 32));
        foreach (var (items, body) in blocks.Append((0, [])))
        {
            if (independent) crc = (uint)(fingerprint % (1UL << 32));
            byte[] checkedPart = [.. BitConverter.GetBytes(body.Length), .. BitConverter.GetBytes(items), .. body];
            crc = Crc(crc, checkedPart);
            all.AddRange([.. checkedPart, .. BitConverter.GetBytes(crc)]);
        }
        return [.. all];
    }
}
