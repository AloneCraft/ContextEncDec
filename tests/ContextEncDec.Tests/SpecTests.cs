using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ContextEncDec.Tests;

/// <summary>仕様書から別に作った 2 つの実装と、同じバイト列になること。</summary>
public class SpecTests
{
    [Theory]
    [InlineData(1, 300, 40)]
    [InlineData(1000, 60, 400)]
    [InlineData(2000, 6, 5000)]
    public void 簡単な実装と同じバイト列になる(ulong firstSeed, int scripts, int length)
    {
        for (ulong seed = firstSeed; seed < firstSeed + (ulong)scripts; seed++)
        {
            var (specs, ops) = Scripts.Random(seed, length);
            var model = new ScriptContext(specs, ops);
            byte[] bytes = ContextCoder.Encode(ops, model);
            Assert.Equal(SimpleCoder.Encode(specs, ops), bytes);
            Assert.Equal(ops, ContextCoder.Decode(bytes, model));
        }
    }

    [Fact]
    public void 覚えた文字列を忘れる所も同じ()
    {
        // 登録数の上限(65,536)を越える所と、文字数の合計の上限(4,194,304)を越える所。
        var many = Enumerable.Range(0, 65_600).Select(i => new Op('t', 0, 0, 0, 0, (i % 65_560).ToString("x"))).ToArray();
        CheckText(many, repeats: false);
        string filler = new('k', 1_048_577);
        var big = Enumerable.Range(0, 12).Select(i => new Op('t', 0, 0, 0, 0, i % 5 == 4 ? "0" + filler : i % 5 + filler)).ToArray();
        CheckText(big, repeats: true);                      // 過去のバイトを忘れる上限(1,048,576)も越える
    }

    private static void CheckText(Op[] ops, bool repeats)
    {
        ModelSpec[] specs = [new('t', 1, Repeats: repeats)];
        var model = new ScriptContext(specs, ops);
        byte[] bytes = ContextCoder.Encode(ops, model);
        Assert.Equal(SimpleCoder.Encode(specs, ops), bytes);
        Assert.Equal(ops, ContextCoder.Decode(bytes, model));
    }

    /// <summary>prototype/check10b_impl/ced.py で作った見本(Vectors/make_vectors.py)。壊した入力の読み方も比べる。</summary>
    [Fact]
    public void Pythonの実装と同じになる()
    {
        using var file = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Vectors", "vectors.json")));
        int damaged = 0;
        foreach (var item in file.RootElement.GetProperty("cases").EnumerateArray())
        {
            var specs = item.GetProperty("models").EnumerateArray().Select(ReadSpec).ToArray();
            var ops = item.GetProperty("ops").EnumerateArray().Select(ReadOp).ToArray();
            var model = new ScriptContext(specs, ops);
            byte[] expected = Convert.FromHexString(item.GetProperty("hex").GetString()!);
            Assert.Equal(expected, ContextCoder.Encode(ops, model));
            Assert.Equal(expected, SimpleCoder.Encode(specs, ops));
            Assert.Equal(ops, ContextCoder.Decode(expected, model));

            foreach (var broken in item.GetProperty("damaged").EnumerateArray())
            {
                string? digest = null;
                long used = 0;
                try
                {
                    model.Reset();
                    var d = new RangeDecoder(Convert.FromHexString(broken[0].GetString()!));
                    var read = model.Code(ref d, []);
                    used = d.Finish();
                    digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', read.Select(Scripts.Show)))))[..16];
                }
                catch (InvalidDataException) { }
                Assert.Equal(broken[1].GetString(), digest);
                if (digest is not null) Assert.Equal(broken[2].GetInt64(), used);
                damaged++;
            }
        }
        Assert.Equal(1500, damaged);
    }

    internal static ModelSpec ReadSpec(JsonElement e) => e[0].GetString()![0] switch
    {
        'y' => new('y', e[2].GetInt32(), e[1].GetInt32()),
        't' => new('t', e[1].GetInt32(), Repeats: e[2].GetBoolean()),
        'n' => new('n', e[2].GetInt32(), Style: Enum.Parse<NumberStyle>(e[1].GetString()!), LearnedBits: e[3].GetInt32()),
        var kind => new(kind, e[1].GetInt32()),
    };

    internal static Op ReadOp(JsonElement e)
    {
        char kind = e[0].GetString()![0];
        string? text = e[3].GetString();
        if (kind == 't')
        {
            byte[]? b = text is null ? null : Convert.FromHexString(text);
            return new(kind, e[1].GetInt32(), e[2].GetInt32(), 0, 0, b is null ? null : string.Concat(Enumerable.Range(0, b.Length / 2).Select(i => (char)(b[i * 2] | b[i * 2 + 1] << 8))));
        }
        return new(kind, e[1].GetInt32(), e[2].GetInt32(), kind == 's' ? (ulong)long.Parse(text!) : ulong.Parse(text!), e[4].GetInt32());
    }
}
