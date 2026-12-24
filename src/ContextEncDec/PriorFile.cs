using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace ContextEncDec;

/// <summary>事前学習のファイル(仕様書 8.4 節)の読み書き。</summary>
internal static class PriorFile
{
    private const int MaxLearned = 31, Cells = 15;

    private static readonly UTF8Encoding s_utf8 = new(false, throwOnInvalidBytes: true);

    // ---- 書く ----

    /// <param name="state">書く状態。</param>
    /// <param name="initial">同じ形のモデルの、宣言したときの状態。</param>
    public static byte[] Write(StartState state, StartState initial)
    {
        var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, s_utf8);
        Write(writer, state, initial);
        writer.Flush();
        return stream.ToArray();
    }

    private static void Write(BinaryWriter writer, StartState state, StartState initial)
    {
        writer.Write7BitEncodedInt(state.Symbols.Length);
        writer.Write7BitEncodedInt(state.Bits.Length);
        var changed = new List<int>();
        for (int i = 0; i < state.Symbols.Length; i++)
            if (!Numbers(ref state.Symbols[i]).SequenceEqual(Numbers(ref initial.Symbols[i]))) changed.Add(i);
        writer.Write7BitEncodedInt(changed.Count);
        int previous = 0;
        foreach (int i in changed)
        {
            var numbers = Numbers(ref state.Symbols[i]);
            writer.Write7BitEncodedInt(i - previous);
            previous = i;
            writer.Write((byte)numbers[Cells]);
            int count = Cells;
            while (count > 0 && numbers[count - 1] == 32768) count--;         // 残りは 32768 と決まっているので省く
            writer.Write((byte)count);
            foreach (ushort c in numbers[..count]) writer.Write(c);
        }
        foreach (var bit in state.Bits) { writer.Write(bit.P0); writer.Write((byte)bit.N); }
        foreach (string[] words in state.Words)
        {
            writer.Write7BitEncodedInt(words.Length);
            foreach (string word in words) writer.Write(word);
        }
        for (int i = 0; i < state.Children.Length; i++) Write(writer, state.Children[i], initial.Children[i]);
    }

    private static Span<ushort> Numbers(ref Cdf16 table) => MemoryMarshal.CreateSpan(ref Cdf16.First(ref table), Cells + 1);

    // ---- 読む ----

    /// <summary>全部を確かめてから、読んだ状態を返す。形が合わないか、壊れていれば例外にする。</summary>
    /// <param name="bytes">ファイルの中身。</param>
    /// <param name="initial">読み込むモデルの、宣言したときの状態。変えない。</param>
    public static StartState Read(ReadOnlySpan<byte> bytes, StartState initial)
    {
        var reader = new Reader(bytes);
        var state = Read(ref reader, initial);
        if (reader.Left != 0) Mismatch("後ろに余分なデータがあります。");
        return state;
    }

    private static StartState Read(ref Reader reader, StartState initial)
    {
        if (reader.Number() != initial.Symbols.Length || reader.Number() != initial.Bits.Length) Mismatch("表の数が違います。");
        var symbols = (Cdf16[])initial.Symbols.Clone();
        int changed = reader.Number();
        if (changed > symbols.Length) Mismatch("表の数が違います。");
        long index = 0;
        for (int k = 0; k < changed; k++)
        {
            int step = reader.Number();
            index += step;
            if (index >= symbols.Length || k > 0 && step == 0) Mismatch("表の番号が違います。");
            ReadTable(ref reader, Numbers(ref symbols[index]));
        }
        var bits = new BitModel[initial.Bits.Length];
        for (int i = 0; i < bits.Length; i++)
        {
            ushort zero = reader.UInt16();
            byte learned = reader.Byte();
            if (zero == 0 || learned > MaxLearned) Mismatch("確率表の値が範囲外です。");
            bits[i] = new BitModel { P0 = zero, N = learned };
        }
        var words = new string[initial.Words.Length][];
        for (int i = 0; i < words.Length; i++) words[i] = ReadWords(ref reader);
        var children = new StartState[initial.Children.Length];
        for (int i = 0; i < children.Length; i++) children[i] = Read(ref reader, initial.Children[i]);
        return new StartState(symbols, bits, words, children);
    }

    private static void ReadTable(ref Reader reader, Span<ushort> numbers)
    {
        byte learned = reader.Byte(), count = reader.Byte();
        if (learned > MaxLearned || count > Cells) Mismatch("確率表の値が範囲外です。");
        int previous = 0;
        for (int i = 0; i < Cells; i++)
        {
            int c = i < count ? reader.UInt16() : 32768;
            if (c < previous || c > 32768) Mismatch("確率表の値が範囲外です。");
            numbers[i] = (ushort)c;
            previous = c;
        }
        numbers[Cells] = learned;
    }

    private static string[] ReadWords(ref Reader reader)
    {
        int count = reader.Number();
        if (count > reader.Left) Truncated();                                 // 1 個に 1 バイト以上かかる。確保の前に確かめる
        var words = new string[count];
        var seen = new HashSet<string>();
        for (int i = 0; i < count; i++)
        {
            try { words[i] = s_utf8.GetString(reader.Bytes(reader.Number())); }
            catch (DecoderFallbackException) { Mismatch("文字列が UTF-8 として正しくありません。"); }
            if (!seen.Add(words[i])) Mismatch("同じ文字列が 2 回あります。");
        }
        return words;
    }

    [DoesNotReturn]
    private static void Truncated() => Mismatch("途中で切れています。");

    [DoesNotReturn]
    private static void Mismatch(string reason) => Throw.Corrupt("事前学習のデータが、このモデルの形と合いません。" + reason);

    private ref struct Reader(ReadOnlySpan<byte> bytes)
    {
        private ReadOnlySpan<byte> _rest = bytes;

        public readonly int Left => _rest.Length;

        public ReadOnlySpan<byte> Bytes(int count)
        {
            if (count > _rest.Length) Truncated();
            var bytes = _rest[..count];
            _rest = _rest[count..];
            return bytes;
        }

        public byte Byte() => Bytes(1)[0];

        public ushort UInt16() => BinaryPrimitives.ReadUInt16LittleEndian(Bytes(2));

        /// <summary>7 ビットずつの可変長整数。0〜2^31−1 だけを通す。</summary>
        public int Number()
        {
            ulong value = 0;
            for (int shift = 0; shift < 35; shift += 7)
            {
                byte b = Byte();
                value |= (ulong)(b & 127) << shift;
                if (b >= 128) continue;
                if (value > int.MaxValue) break;
                return (int)value;
            }
            Mismatch("数が範囲外です。");
            return 0;
        }
    }
}
