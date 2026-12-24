using System.Globalization;
using ContextEncDec.Probe;

namespace ContextEncDec.Tests;

/// <summary>値モデルの宣言。Kind は y=Symbols、f=Flag、i=Integer、t=Text、n=Number。</summary>
public sealed record ModelSpec(char Kind, int Contexts, int Symbols = 0, bool Repeats = false, NumberStyle Style = default, int LearnedBits = 12);

/// <summary>1 回の書込み。Kind は、宣言の印のほかに r=Raw、u=Uniform、s=CodeSigned。Extra はビット数か件数。</summary>
public sealed record Op(char Kind, int Model, int Context, ulong Value, int Extra, string? Text = null);

/// <summary>決めた手順どおりに、いろいろな部品を混ぜて書くモデル。別の実装との突き合わせに使う。</summary>
public sealed class ScriptContext : ContextModel<Op[]>
{
    private readonly object[] _models;
    private readonly Op[] _ops;

    public ScriptContext(IEnumerable<ModelSpec> specs, Op[] ops)
    {
        _ops = ops;
        _models = [.. specs.Select(s => (object)(s.Kind switch
        {
            'y' => Symbols(s.Symbols, s.Contexts),
            'f' => Flag(s.Contexts),
            'i' => Integer(s.Contexts),
            't' => Text(s.Contexts, s.Repeats),
            _ => Number(s.Style, s.Contexts, s.LearnedBits),
        }))];
    }

    public override Op[] Code<TC>(ref TC c, Op[] value)
    {
        var read = new Op[_ops.Length];
        for (int i = 0; i < _ops.Length; i++)
        {
            var op = _ops[i];
            var v = TC.IsDecoding ? op with { Value = 0, Text = null } : value[i];      // 復号では、値だけを隠す
            read[i] = op.Kind switch
            {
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
            .. Enum.GetValues<NumberStyle>().Select(s => new ModelSpec('n', 1 + dice.Next(3), Style: s, LearnedBits: 1 + dice.Next(16))),
        ];
        int[] counts = [1, 2, 3, 255, 256, 257, 65535, 65536, 65537, 1 << 30, int.MaxValue];
        int count = counts[dice.Next(counts.Length)];
        var words = Samples.Words(40, seed);
        var last = new int[specs.Length];
        var ops = new Op[length];
        for (int i = 0; i < length; i++)
        {
            int m = dice.Next(specs.Length + 3) - 3;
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
                _ => Number(s.Style, m, context),
            };
        }
        return (specs, ops);

        Op Number(NumberStyle style, int m, int context)
        {
            int n = style == NumberStyle.Ascending || dice.Chance(70) ? count : counts[dice.Next(counts.Length)];
            long next = style == NumberStyle.Ascending
                ? last[m] + (dice.Chance(80) ? dice.Next(3) : dice.Next(1 + count / 50))
                : dice.Next(5) switch { 0 => last[m], 1 or 2 => last[m] + 1L, 3 => dice.Next(n), _ => n - 1 };
            last[m] = (int)Math.Min(next, n - 1);
            return new('n', m, context, (ulong)last[m], n);
        }
    }

    public static string Show(Op op) => op.Kind switch
    {
        't' => op.Text is null ? "-" : Convert.ToHexStringLower(op.Text.SelectMany(ch => new[] { (byte)ch, (byte)(ch >> 8) }).ToArray()),
        's' => ((long)op.Value).ToString(CultureInfo.InvariantCulture),
        _ => op.Value.ToString(CultureInfo.InvariantCulture),
    };
}
