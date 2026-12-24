using System.Security.Cryptography;
using System.Text;

namespace ContextEncDec.Tests;

/// <summary>仕様書 8.3、8.4 節の文章から、別に書いた指紋と Stream の形式。本体と同じバイト列になるかを確かめる手本。</summary>
internal static class SimpleFile
{
    /// <summary>
    /// モデル 1 つ分の表を、宣言した順に並べる。名前は <see cref="SimpleCoder"/> が表を引くときのもの。
    /// 使うことのない表の名前は、番号で区別する。Texts は、文字列の項目の番号。
    /// </summary>
    /// <param name="specs">値モデルの宣言。</param>
    /// <param name="first">先頭の値モデルの番号。</param>
    public static (List<(object Key, int Kinds)> Cdf, List<object> Bits, List<int> Texts) Layout(ModelSpec[] specs, int first = 0)
    {
        List<(object Key, int Kinds)> cdf = [];
        List<object> bits = [];
        List<int> texts = [];
        for (int m = first; m < first + specs.Length; m++)
        {
            var s = specs[m - first];
            switch (s.Kind)
            {
                case 'y' when s.Symbols <= 16: for (int c = 0; c < s.Contexts; c++) cdf.Add(((m, c), s.Symbols)); break;
                case 'y':
                    for (int c = 0; c < s.Contexts; c++) cdf.Add(((m, c), (int)Math.Ceiling(s.Symbols / 16.0)));
                    for (int c = 0; c < s.Contexts; c++) for (int high = 0; high < 16; high++) cdf.Add(((m, c, high), 16));
                    break;
                case 'f': for (int c = 0; c < s.Contexts; c++) bits.Add((m, c)); break;
                case 'i': Integer(m, s.Contexts); break;
                case 't':
                    for (int c = 0; c < s.Contexts; c++) cdf.Add(((m, "種別", c), 4));
                    Integer((m, "番号"), s.Contexts);
                    Integer((m, "バイト数"), 1);
                    Bytes(m, s.Repeats);
                    texts.Add(m);
                    break;
                case 'n': Number(m, s); break;
                case 'c': bits.Add((m, "全部1")); Integer((m, "回数"), 1); break;
                case 'o': Integer((m, "共通"), 1); Integer((m, "残り"), 1); Bytes(m, s.Repeats); break;
                case 'p':
                    Integer((m, "件数"), 1);
                    for (int c = 0; c < s.Contexts; c++) bits.Add((m, "有無", c));
                    Number(m, s);
                    break;
            }
        }
        return (cdf, bits, texts);

        void Integer(object name, int contexts)
        {
            for (int c = 0; c < contexts; c++) for (int turn = 0; turn < 5; turn++) cdf.Add(((name, "けた数", c, turn), 16));
            for (int digits = 0; digits <= 64; digits++) cdf.Add(((name, "上位", digits), digits switch { 0 or 1 => 1, 2 => 2, 3 => 4, 4 => 8, _ => 16 }));
        }
        void Bytes(int m, bool repeats)
        {
            for (int before = 0; before < 256; before++) cdf.Add(((m, "上", before), 16));
            for (int before = 0; before < 256; before++) for (int high = 0; high < 16; high++) cdf.Add(((m, "下", before, high), 16));
            if (repeats) for (int run = 0; run < 32; run++) bits.Add((m, "当たり", run));
        }
        void Number(int m, ModelSpec s)
        {
            if (s.Style == NumberStyle.Runs) for (int c = 0; c < s.Contexts; c++) for (int move = 0; move < 3; move++) cdf.Add(((m, "動き", c, move), 3));
            if (s.Style == NumberStyle.Ascending) Integer((m, "差"), s.Contexts * 3);
            if (s.Style == NumberStyle.Follow) for (int hit = 0; hit < 48; hit++) bits.Add((m, "当たり", hit));
            if (s.Style is NumberStyle.Runs or NumberStyle.Frequent or NumberStyle.Follow)
                for (int c = 0; c < s.Contexts; c++) for (long node = 0; node < (long)Math.Pow(2, s.LearnedBits); node++) bits.Add((m, "けた", c, node));
        }
    }

    /// <summary>指紋の元になるバイト列。子の分は、呼ぶ側が続けて足す。</summary>
    public static byte[] Shape(byte plan, params ModelSpec[] specs) => Shape(plan, specs, 0, new SimpleState());

    public static byte[] Shape(byte plan, ModelSpec[] specs, int first, SimpleState state)
    {
        var (cdf, bits, texts) = Layout(specs, first);
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write(plan); w.Write((byte)0); w.Write((byte)0); w.Write((byte)0);
        w.Write(cdf.Count); w.Write(bits.Count);
        foreach (var (key, kinds) in cdf)
        {
            var (c, n) = state.Tables.GetValueOrDefault(key, (SimpleCoder.Even(kinds), 0));
            foreach (int x in c) w.Write((ushort)x);
            w.Write((ushort)n);
        }
        foreach (object key in bits)
        {
            var (p0, n) = state.Coins.GetValueOrDefault(key, (32768, 0));
            w.Write((ushort)p0);
            w.Write((ushort)n);
        }
        foreach (int m in texts)
            foreach (string word in state.Words.GetValueOrDefault(m, []))
            {
                foreach (char ch in word) w.Write((ushort)ch);
                w.Write((ushort)0);
            }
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
