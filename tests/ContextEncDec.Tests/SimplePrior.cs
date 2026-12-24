using System.Numerics;
using System.Text;

namespace ContextEncDec.Tests;

/// <summary>1 通の始まりの状態。表は、使う所の名前で引く。変えていない表は入れない。</summary>
internal sealed class SimpleState
{
    public readonly Dictionary<object, (int[] C, int N)> Tables = [];
    public readonly Dictionary<object, (int P0, int N)> Coins = [];
    /// <summary>文字列の項目(値モデルの番号)ごとの、固定の文字列。</summary>
    public readonly Dictionary<int, string[]> Words = [];
}

/// <summary>仕様書 7.3、8.4 節の文章から、別に書いた事前学習。本体と同じファイルになるかを確かめる手本。</summary>
internal static class SimplePrior
{
    /// <param name="sections">モデルごとの宣言。親、子を登録順に並べる。値モデルの番号は、全体を通して数える。</param>
    public static (byte[] File, SimpleState State) Train(ModelSpec[][] sections, Op[][] messages, int confidence, int minimum)
    {
        ModelSpec[] specs = [.. sections.SelectMany(s => s)];
        var state = new SimpleState();
        // 1 回目: 文字列の出た回数。
        for (int m = 0; m < specs.Length; m++)
        {
            if (specs[m].Kind != 't') continue;
            var often = messages.SelectMany(ops => ops).Where(op => op.Kind == 't' && op.Model == m && op.Text is not null)
                .GroupBy(op => op.Text!).Where(g => g.Count() >= minimum && IsText(g.Key)).ToList();
            often.Sort((a, b) => a.Count() != b.Count() ? a.Count() - b.Count() : string.CompareOrdinal(a.Key, b.Key));
            state.Words[m] = [.. often.Skip(Math.Max(0, often.Count - 4096)).Select(g => g.Key)];
        }
        // 2 回目: 固定の文字列がある状態で、記号の回数。1 通ごとに初めから。
        var used = new Dictionary<object, long[]>();
        foreach (var ops in messages)
        {
            var coder = new SimpleCoder(state) { Used = used };
            coder.Write(specs, ops);
        }
        int at = 0;
        foreach (var section in sections)
        {
            var (cdf, bits, _) = SimpleFile.Layout(section, at);
            foreach (var (key, kinds) in cdf)
            {
                if (!used.TryGetValue(key, out long[]? n)) continue;
                int[] start = SimpleCoder.Even(kinds), c = new int[15];
                for (int i = 0; i < 15; i++) c[i] = Round((BigInteger)n.Take(i + 1).Sum() * 32768 + 2 * start[i], n.Sum() + 2);
                state.Tables[key] = (c, confidence);
            }
            foreach (object key in bits)
                if (used.TryGetValue(key, out long[]? n)) state.Coins[key] = (Math.Min(65472, Math.Max(64, Round((BigInteger)n[0] * 65536 + 65536, n.Sum() + 2))), confidence);
            at += section.Length;
        }
        return (Write(sections, state), state);
    }

    private static int Round(BigInteger value, long by) => (int)((2 * value + by) / (2 * by));       // 四捨五入

    private static bool IsText(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (!char.IsSurrogate(text[i])) continue;
            if (!char.IsHighSurrogate(text[i]) || i + 1 == text.Length || !char.IsLowSurrogate(text[i + 1])) return false;
            i++;
        }
        return true;
    }

    public static byte[] Write(ModelSpec[][] sections, SimpleState state)
    {
        var all = new List<byte>();
        int first = 0;
        foreach (var section in sections)
        {
            var (cdf, bits, texts) = SimpleFile.Layout(section, first);
            V(cdf.Count);
            V(bits.Count);
            int[] changed = [.. Enumerable.Range(0, cdf.Count).Where(i => state.Tables.TryGetValue(cdf[i].Key, out var t) && !(t.N == 0 && t.C.SequenceEqual(SimpleCoder.Even(cdf[i].Kinds))))];
            V(changed.Length);
            for (int k = 0; k < changed.Length; k++)
            {
                V(k == 0 ? changed[0] : changed[k] - changed[k - 1]);
                var (c, n) = state.Tables[cdf[changed[k]].Key];
                int m = Array.FindLastIndex(c, x => x != 32768) + 1;
                all.Add((byte)n);
                all.Add((byte)m);
                foreach (int x in c[..m]) U16(x);
            }
            foreach (object key in bits)
            {
                var (p0, n) = state.Coins.GetValueOrDefault(key, (32768, 0));
                U16(p0);
                all.Add((byte)n);
            }
            foreach (int m in texts)
            {
                string[] words = state.Words.GetValueOrDefault(m, []);
                V(words.Length);
                foreach (string word in words) { byte[] utf8 = Encoding.UTF8.GetBytes(word); V(utf8.Length); all.AddRange(utf8); }
            }
            first += section.Length;
        }
        return [.. all];

        void V(int v) { for (; v >= 128; v /= 128) all.Add((byte)(v % 128 + 128)); all.Add((byte)v); }
        void U16(int v) { all.Add((byte)(v % 256)); all.Add((byte)(v / 256)); }
    }
}
