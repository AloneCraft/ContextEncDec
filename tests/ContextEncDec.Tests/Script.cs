using System.Globalization;
using ContextEncDec.Probe;

namespace ContextEncDec.Tests;

/// <summary>
/// 値モデルの宣言。Kind は y=Symbols、f=Flag、i=Integer、t=Text、n=Number、c=Counts、o=SortedText、k=Keys、p=Reference。
/// Reference では、Symbols に番号表の番号を入れる。
/// </summary>
public sealed record ModelSpec(char Kind, int Contexts, int Symbols = 0, bool Repeats = false, NumberStyle Style = default, int LearnedBits = 12);

/// <summary>
/// 1 回の書込み。Kind は、宣言の印のほかに r=Raw、u=Uniform、s=CodeSigned、w=Within、b=Counts の Begin。Extra はビット数か件数。
/// w では Max が最大、b では Text が「,」で区切った回数、k では Text が足すキー、p では Text が親のキーで、
/// Extra は 0=Code、1=CodeOrNull、2=候補から(Max の上位が先頭、下位 32 ビットが件数)。
/// </summary>
public sealed record Op(char Kind, int Model, int Context, ulong Value, int Extra, string? Text = null, ulong Max = 0);

/// <summary>決めた手順どおりに、いろいろな部品を混ぜて書くモデル。別の実装との突き合わせに使う。</summary>
public sealed class ScriptContext : ContextModel<Op[]>
{
    private readonly object[] _models;
    private readonly Op[] _ops;

    public ScriptContext(IEnumerable<ModelSpec> specs, Op[] ops)
    {
        _ops = ops;
        var models = new List<object>();
        foreach (var s in specs) models.Add(s.Kind switch
        {
            'c' => Counts(),
            'o' => SortedText(s.Repeats),
            'k' => Keys<string>(),
            'p' => Reference((KeyNumbers<string>)models[s.Symbols], s.Style, s.Contexts, s.LearnedBits),
            'y' => Symbols(s.Symbols, s.Contexts),
            'f' => Flag(s.Contexts),
            'i' => Integer(s.Contexts),
            't' => Text(s.Contexts, s.Repeats),
            _ => Number(s.Style, s.Contexts, s.LearnedBits),
        });
        _models = [.. models];
    }

    public override Op[] Code<TC>(ref TC c, Op[] value)
    {
        var ops = TC.IsDecoding ? _ops : value;
        var read = new Op[ops.Length];
        for (int i = 0; i < ops.Length; i++)
        {
            var op = ops[i];
            var v = TC.IsDecoding ? op with { Value = 0, Text = op.Kind == 'k' ? op.Text : null } : value[i];      // 復号では、値だけを隠す
            read[i] = op.Kind switch
            {
                'w' => op with { Value = Within(ref c, v.Value, op.Max) },
                'b' => Begin(ref c, (CountModel)_models[op.Model], v, op),
                'c' => op with { Value = (ulong)((CountModel)_models[op.Model]).Code(ref c, (int)v.Value) },
                'o' => op with { Text = ((SortedTextModel)_models[op.Model]).Code(ref c, v.Text!) },
                'k' => Add(ref c, (KeyNumbers<string>)_models[op.Model], v),
                'p' => op with { Text = Refer(ref c, (ReferenceModel<string>)_models[op.Model], v.Text, op) },
                'r' => op with { Value = c.Raw((uint)v.Value, op.Extra) },
                'u' => op with { Value = c.Uniform((uint)v.Value, (uint)op.Extra) },
                'y' => op with { Value = (ulong)((SymbolModel)_models[op.Model]).Code(ref c, (int)v.Value, op.Context) },
                'f' => op with { Value = ((FlagModel)_models[op.Model]).Code(ref c, v.Value != 0, op.Context) ? 1u : 0 },
                'i' => op with { Value = ((IntModel)_models[op.Model]).Code(ref c, v.Value, op.Context) },
                's' => op with { Value = (ulong)((IntModel)_models[op.Model]).CodeSigned(ref c, (long)v.Value, op.Context) },
                't' => op with { Text = ((TextModel)_models[op.Model]).CodeOrNull(ref c, v.Text, op.Context) },
                _ => op with { Value = (ulong)((NumberModel)_models[op.Model]).Code(ref c, (int)v.Value, op.Extra, op.Context) },
            };
        }
        return read;
    }

    private static Op Begin<TC>(ref TC c, CountModel model, Op v, Op op) where TC : struct, IContextCoder, allows ref struct
    {
        model.Begin(ref c, TC.IsDecoding ? [] : [.. v.Text!.Split(',').Select(int.Parse)], op.Extra);
        return op;
    }

    private static Op Add<TC>(ref TC c, KeyNumbers<string> keys, Op op) where TC : struct, IContextCoder, allows ref struct
    {
        keys.Add(ref c, op.Text!);
        return op;
    }

    private static string? Refer<TC>(ref TC c, ReferenceModel<string> model, string? key, Op op) where TC : struct, IContextCoder, allows ref struct => op.Extra switch
    {
        0 => model.Code(ref c, key!, op.Context),
        1 => model.CodeOrNull(ref c, key, op.Context),
        _ => model.Code(ref c, key!, new KeyRange((int)(op.Max >> 32), (int)op.Max), op.Context),
    };
}

public static class Scripts
{
    /// <summary>無作為な手順。件数や値は、端に寄ったものを多めに混ぜる。</summary>
    public static (ModelSpec[] Specs, Op[] Ops) Random(ulong seed, int length)
    {
        var dice = new Samples.Dice(seed);
        ModelSpec[] specs =
        [
            new('y', 1 + dice.Next(4), 1 + dice.Next(16)), new('y', 1 + dice.Next(4), 17 + dice.Next(240)), new('f', 1 + dice.Next(5)), new('i', 1 + dice.Next(3)),
            new('t', 2), new('t', 1, Repeats: true),
            .. Enum.GetValues<NumberStyle>().Select(s => new ModelSpec('n', s == NumberStyle.Follow ? 1 : 1 + dice.Next(3), Style: s, LearnedBits: 1 + dice.Next(16))),
            new('c', 1), new('o', 1), new('o', 1, Repeats: true), new('k', 1),
        ];
        int keys = specs.Length - 1;
        specs = [.. specs, .. Enum.GetValues<NumberStyle>().Select(s => new ModelSpec('p', s == NumberStyle.Follow ? 1 : 1 + dice.Next(3), keys, Style: s, LearnedBits: 1 + dice.Next(16)))];
        const int Within = -4;
        int[] counts = [1, 2, 3, 255, 256, 257, 65535, 65536, 65537, 1 << 30, int.MaxValue];
        int count = counts[dice.Next(counts.Length)];
        var words = Samples.Words(40, seed);
        // 並べた文字列。UTF-8 に直せないものは除く。
        string[] sorted = [.. Samples.Words(60, seed + 1).Where(w => w is not null && !w.Any(char.IsSurrogate)).Select(w => w!)];
        Array.Sort(sorted, string.CompareOrdinal);
        var at = new int[specs.Length];
        var left = new int[specs.Length][];
        var last = new int[specs.Length];
        var ops = new Op[length];
        string[] parents = [.. Enumerable.Range(0, dice.Next(3) switch { 0 => 1, 1 => 5, _ => 300 }).Select(i => "親" + i)];
        parents = parents[..Math.Min(parents.Length, length)];
        int followCount = Math.Min(count, 65_536);
        for (int i = 0; i < length; i++)
        {
            if (i < parents.Length) { ops[i] = new('k', keys, 0, 0, 0, parents[i]); continue; }
            int m = dice.Next(specs.Length + 4) - 4;
            if (m == Within) { ulong max = dice.Chance(20) ? ulong.MaxValue : dice.AnySize(), at64 = dice.Next(4) switch { 0 => 0, 1 => max, 2 => max - Math.Min(max, (ulong)dice.Next(300)), _ => dice.Next64() % Math.Max(1, max) }; ops[i] = new('w', 0, 0, at64, 0, Max: max); continue; }
            if (m == -1) { int bits = dice.Next(33); ops[i] = new('r', 0, 0, bits == 0 ? 0 : dice.Next64() >> 64 - bits, bits); continue; }
            if (m == -2) { int n = dice.Chance(50) ? counts[dice.Next(counts.Length)] : 1 + dice.Next(int.MaxValue); ops[i] = new('u', 0, 0, (ulong)(dice.Next(3) switch { 0 => 0, 1 => n - 1, _ => dice.Next(n) }), n); continue; }
            if (m == -3) { ops[i] = new('s', 3, dice.Next(specs[3].Contexts), dice.Chance(5) ? 1UL << 63 : (ulong)((long)(dice.AnySize() >> 1) * (dice.Chance(50) ? 1 : -1)), 0); continue; }
            var s = specs[m];
            int context = dice.Next(s.Contexts);
            ops[i] = s.Kind switch
            {
                'y' => new('y', m, context, (ulong)(dice.Chance(60) ? s.Symbols - 1 : dice.Next(s.Symbols)), 0),
                'f' => new('f', m, context, dice.Chance(5) ? 1u : 0, 0),
                'i' => new('i', m, context, dice.Chance(5) ? ulong.MaxValue : dice.AnySize(), 0),
                't' => new('t', m, context, 0, 0, words[dice.Next(words.Count)]),
                'c' => Counted(m),
                'o' => new('o', m, 0, 0, 0, sorted[at[m]++ % sorted.Length]),
                'k' => new('r', 0, 0, 1, 1),                                      // 使い始めた後は足せない
                'p' => Refer(s.Style, m, context),
                _ => Number(s.Style, m, context),
            };
        }
        return (specs, ops);

        Op Counted(int m)
        {
            if (left[m] is { } counts && counts.Sum() > 0)
            {
                int pick = dice.Next(counts.Sum()), value = 0;
                while (pick >= counts[value]) pick -= counts[value++];
                counts[value]--;
                return new('c', m, 0, (ulong)value, 0);
            }
            bool one = dice.Chance(30);
            left[m] = [.. Enumerable.Range(0, 1 + dice.Next(9)).Select(_ => one ? 1 : 1 + dice.Next(1 + dice.Next(12)))];
            return new('b', m, 0, 0, left[m].Length, string.Join(',', left[m]));
        }

        Op Refer(NumberStyle style, int m, int context)
        {
            int from = style == NumberStyle.Ascending ? last[m] : 0;
            int pick = style == NumberStyle.Ascending ? Math.Min(parents.Length - 1, from + dice.Next(3)) : dice.Chance(50) ? Math.Min(last[m] + 1, parents.Length - 1) : dice.Next(parents.Length);
            last[m] = pick;
            if (dice.Chance(20)) return new('p', m, context, 0, 1, null);
            if (style is NumberStyle.Follow or NumberStyle.Ascending || dice.Chance(50)) return new('p', m, context, 0, dice.Next(2), parents[pick]);
            int first = dice.Next(pick + 1), size = pick - first + 1 + dice.Next(parents.Length - pick);
            return new('p', m, context, 0, 2, parents[pick], (ulong)first << 32 | (uint)size);
        }

        Op Number(NumberStyle style, int m, int context)
        {
            int n = style == NumberStyle.Follow ? followCount : style == NumberStyle.Ascending || dice.Chance(70) ? count : counts[dice.Next(counts.Length)];
            long next = style == NumberStyle.Ascending
                ? last[m] + (dice.Chance(80) ? dice.Next(3) : dice.Next(1 + count / 50))
                : style == NumberStyle.Follow && dice.Chance(70) ? (last[m] * 7L + 3) % Math.Min(n, 11)      // 同じ並びを繰り返す
                : dice.Next(5) switch { 0 => last[m], 1 or 2 => last[m] + 1L, 3 => dice.Next(n), _ => n - 1 };
            last[m] = (int)Math.Min(next, n - 1);
            return new('n', m, context, (ulong)last[m], n);
        }
    }

    public static string Show(Op op) => op.Kind switch
    {
        'k' or 'b' => ".",
        't' or 'o' or 'p' => op.Text is null ? "-" : Convert.ToHexStringLower(op.Text.SelectMany(ch => new[] { (byte)ch, (byte)(ch >> 8) }).ToArray()),
        's' => ((long)op.Value).ToString(CultureInfo.InvariantCulture),
        _ => op.Value.ToString(CultureInfo.InvariantCulture),
    };
}
