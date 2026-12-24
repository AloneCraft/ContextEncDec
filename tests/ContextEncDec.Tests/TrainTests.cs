using ContextEncDec.Probe;

namespace ContextEncDec.Tests;

/// <summary>事前学習(仕様書 7.3、8.4 節)。</summary>
public class TrainTests
{
    private static readonly List<List<Sale>> s_messages = [.. Samples.Sales(3000).Chunk(3).Select(chunk => chunk.ToList())];

    private static ListContext<Sale, SaleContext> NewModel() => new();

    // ---- 仕様どおりの形 ----

    [Theory]
    [InlineData(1, 12, 60)]
    [InlineData(100, 3, 1500)]
    public void 仕様書から別に書いた実装と同じファイルになる(ulong firstSeed, int scripts, int length)
    {
        for (ulong seed = firstSeed; seed < firstSeed + (ulong)scripts; seed++)
        {
            var (specs, ops) = Scripts.Random(seed, length);
            int confidence = (int)(seed * 7 % 32), minimum = 1 + (int)(seed % 6);
            // 1 通目は長く、残りは途中まで。
            Op[][] messages = [ops, ops[..(length / 2)], ops[..(length / 3)], []];
            var model = new ScriptContext(specs, ops);
            byte[] file = ContextCoder.Train(messages, model, confidence, minimum);
            var (expected, state) = SimplePrior.Train([specs], messages, confidence, minimum);
            Assert.Equal(expected, file);

            // 学習の直後、読み込んだ後、別の実装。指紋も、書いたバイト列も同じになる。
            var loaded = new ScriptContext(specs, ops);
            loaded.LoadPrior(file);
            ulong fingerprint = SimpleFile.Fingerprint(SimpleFile.Shape(1, specs, 0, state));
            Assert.Equal((fingerprint, fingerprint), (model.Fingerprint, loaded.Fingerprint));
            byte[] bytes = SimpleCoder.Encode(specs, ops, state);
            Assert.Equal(bytes, ContextCoder.Encode(ops, model));
            Assert.Equal(bytes, ContextCoder.Encode(ops, loaded));
            Assert.Equal(ops, ContextCoder.Decode(bytes, loaded));
        }
    }

    [Fact]
    public void 子のモデルも同じファイルになる()
    {
        var (specs, ops) = Scripts.Random(77, 300);
        List<Op[]>[] messages = [[ops[..150], ops[150..]], [], [ops]];             // 1 つの手順を、2 つの要素に分けてもよい
        var model = new ListContext<Op[]>(new ScriptContext(specs, ops));
        byte[] file = ContextCoder.Train(messages, model, 5, 2);

        // 一覧の件数を、番号 0 の整数として前に置く。子の番号は 1 つずつ後ろへずれる。
        ModelSpec[] count = [new('i', 1)], shifted = [.. specs.Select(s => s.Kind == 'p' ? s with { Symbols = s.Symbols + 1 } : s)];
        Op[][] flat = [.. messages.Select(list => (Op[])[new Op('i', 0, 0, (ulong)list.Count, 0), .. list.SelectMany(m => m.Select(op => op with { Model = op.Model + 1 }))])];
        var (expected, state) = SimplePrior.Train([count, shifted], flat, 5, 2);
        Assert.Equal(expected, file);
        Assert.Equal(SimpleFile.Fingerprint(SimpleFile.Shape(1, count, 0, state), SimpleFile.Shape(1, shifted, 1, state)), model.Fingerprint);
        Assert.Equal(SimpleCoder.Encode([.. count, .. shifted], flat[2], state), ContextCoder.Encode(messages[2], model));
    }

    [Fact]
    public void 固定の文字列は忘れず上限にも数えない()
    {
        ModelSpec[] specs = [new('t', 1)];
        static Op Text(string text) => new('t', 0, 0, 0, 0, text);
        Op[] sample = [.. Enumerable.Repeat(Text("固定1"), 6), .. Enumerable.Repeat(Text("固定2"), 7)];
        foreach (int count in new[] { 65_533, 65_534, 65_535, 65_536, 65_537 })
        {
            Op[] ops = [.. Enumerable.Range(0, count).Select(i => Text(i.ToString("x"))), Text("新1"), Text("固定1"), Text("0"), Text("新1"), Text("新2"), Text("固定2"), Text("1")];
            var model = new ScriptContext(specs, ops);
            ContextCoder.Train([sample], model);
            var state = SimplePrior.Train([specs], [sample], 3, 5).State;
            Assert.Equal(["固定1", "固定2"], state.Words[0]);
            byte[] bytes = ContextCoder.Encode(ops, model);
            Assert.Equal(SimpleCoder.Encode(specs, ops, state), bytes);
            Assert.Equal(ops, ContextCoder.Decode(bytes, model));
        }
        string filler = new('k', 1_048_576);
        Op[] big = [.. Enumerable.Range(0, 6).SelectMany(i => new[] { Text(i + filler[1..]), Text("固定1"), Text("0" + filler[1..]) })];
        var large = new ScriptContext(specs, big);
        ContextCoder.Train([sample], large);
        Assert.Equal(SimpleCoder.Encode(specs, big, SimplePrior.Train([specs], [sample], 3, 5).State), ContextCoder.Encode(big, large));
    }

    [Fact]
    public void 固定の文字列は回数の多いほうから4096個まで選ぶ()
    {
        ModelSpec[] specs = [new('t', 1)];
        // 5,000 種類。番号 i の文字列は 5 + i % 3 回。4 回と、UTF-8 に直せないものと、null は選ばない。
        var ops = new List<Op>();
        void Add(string? text, int times) { for (int i = 0; i < times; i++) ops.Add(new('t', 0, 0, 0, 0, text)); }
        for (int i = 0; i < 5000; i++) Add("w" + i, 5 + i % 3);
        Add("4回", 4);
        Add("\uD800", 50);
        Add(null, 50);
        Add("", 40);
        Add("🍺", 30);
        Op[] sample = [.. ops];
        var model = new ScriptContext(specs, sample);
        byte[] file = ContextCoder.Train([sample], model);
        var (expected, state) = SimplePrior.Train([specs], [sample], 3, 5);
        Assert.Equal(expected, file);
        string[] words = state.Words[0];
        Assert.Equal((4096, "🍺", ""), (words.Length, words[^2], words[^1]));
        Assert.Equal(["w1", "w4"], new[] { "w1", "w4" }.Where(words.Contains));      // 6 回以上は全部入る
        Assert.DoesNotContain("4回", words);
        Assert.DoesNotContain("\uD800", words);
        Assert.Equal(sample, ContextCoder.Decode(ContextCoder.Encode(sample, model), model));
    }

    [Fact]
    public void 使わなかった表は初期値のままで確率は端に寄りすぎない()
    {
        ModelSpec[] specs = [new('f', 4), new('y', 2, 5)];
        Op[] ops = [.. Enumerable.Range(0, 200_000).Select(i => new Op('f', 0, i % 2, (ulong)(i % 2), 0)), new('f', 0, 2, 1, 0), new('y', 1, 1, 4, 0)];
        var model = new ScriptContext(specs, ops);
        byte[] file = ContextCoder.Train([ops], model, confidence: 7);
        byte[] expected =
        [
            2, 4, 1,                                                         // 表の数、変化した表の数
            1, 7, 4, .. new[] { 6554, 13107, 19661, 26214 }.SelectMany((c, i) => Bytes((c * 0 + 2 * ((i + 1) * 32768 / 5) + 1) / 3)),
            .. Bytes(65472), 7, .. Bytes(64), 7, .. Bytes(21845), 7, .. Bytes(32768), 0,
        ];
        Assert.Equal(expected, file);

        static byte[] Bytes(int value) => [(byte)value, (byte)(value >> 8)];
    }

    // ---- 決まり ----

    [Fact]
    public void 学習の直後と読み込んだ後が同じ()
    {
        var trained = NewModel();
        byte[] file = ContextCoder.Train(s_messages, trained);
        var loaded = NewModel();
        loaded.LoadPrior(file);
        Assert.Equal(trained.Fingerprint, loaded.Fingerprint);
        Assert.NotEqual(NewModel().Fingerprint, loaded.Fingerprint);
        foreach (var message in s_messages[..20])
        {
            byte[] bytes = ContextCoder.Encode(message, trained);
            Assert.Equal(bytes, ContextCoder.Encode(message, loaded));
            Assert.Equal(message, ContextCoder.Decode(bytes, loaded));
        }
        // 学習しないモデルより小さい。
        var plain = NewModel();
        Assert.True(s_messages.Sum(m => ContextCoder.Encode(m, trained).Length) * 2 < s_messages.Sum(m => ContextCoder.Encode(m, plain).Length));
        ContextCoder.Verify(s_messages[0], trained, (a, b) => a.SequenceEqual(b));

        // 使った後や、別の学習の後でも、同じ見本からは同じファイルになる。
        ContextCoder.Encode(Samples.Sales(500, seed: 9), trained);
        Assert.Equal(file, ContextCoder.Train(s_messages, trained));
        ContextCoder.Train([Samples.Sales(500, seed: 9)], trained, 31, 1);
        Assert.Equal(file, ContextCoder.Train(s_messages, trained));
        // 前の学習は残らない。
        ContextCoder.Train([Samples.Sales(500, seed: 9)], trained, 31, 1);
        trained.LoadPrior(file);
        Assert.Equal(loaded.Fingerprint, trained.Fingerprint);
    }

    [Fact]
    public void 見本がなければ何も変わらない()
    {
        var model = NewModel();
        byte[] file = ContextCoder.Train([], model);
        Assert.Equal(NewModel().Fingerprint, model.Fingerprint);
        model.LoadPrior(ContextCoder.Train(s_messages, NewModel()));
        model.LoadPrior(file);
        Assert.Equal(NewModel().Fingerprint, model.Fingerprint);
    }

    [Fact]
    public void 引数の間違いは例外になる()
    {
        foreach (int confidence in new[] { -1, 32 }) Assert.Throws<ArgumentOutOfRangeException>(() => ContextCoder.Train(s_messages, NewModel(), confidence));
        foreach (int count in new[] { 0, -1 }) Assert.Throws<ArgumentOutOfRangeException>(() => ContextCoder.Train(s_messages, NewModel(), 3, count));
        Assert.Throws<ArgumentNullException>(() => ContextCoder.Train(null!, NewModel()));
        Assert.Throws<ArgumentNullException>(() => ContextCoder.Train<List<Sale>>(s_messages, null!));
    }

    [Fact]
    public void 学習に失敗したら元の状態に戻る()
    {
        var model = NewModel();
        List<List<Sale>> bad = [.. s_messages, [new Sale { Country = (Country)99 }]];
        ulong plain = model.Fingerprint;
        Assert.Throws<ArgumentOutOfRangeException>(() => ContextCoder.Train(bad, model));
        Assert.Equal(plain, model.Fingerprint);
        Assert.Equal(ContextCoder.Encode(s_messages[0], NewModel()), ContextCoder.Encode(s_messages[0], model));

        byte[] file = ContextCoder.Train(s_messages, model);
        ulong trained = model.Fingerprint;
        Assert.Throws<ArgumentOutOfRangeException>(() => ContextCoder.Train(bad, model));
        Assert.Equal(trained, model.Fingerprint);
        var loaded = NewModel();
        loaded.LoadPrior(file);
        Assert.Equal(ContextCoder.Encode(s_messages[0], loaded), ContextCoder.Encode(s_messages[0], model));

        // Prior を持つモデルを、使う前に失敗させても、次には Prior から始まる。
        var prior = new WithPrior { Bytes = file };
        Assert.Throws<ArgumentOutOfRangeException>(() => ContextCoder.Train(bad, prior));
        Assert.Equal(ContextCoder.Encode(s_messages[0], loaded), ContextCoder.Encode(s_messages[0], prior));

        // 数えるための置き場が残っていると、その後もずっと数え続け、メモリが増える。値には出ないので、中を見て確かめる。
        const System.Reflection.BindingFlags inside = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var item = new WordContext(false);
        Assert.Throws<ArgumentException>(() => ContextCoder.Train(["あ", new string('x', 1 << 30 >> 1)], item));
        Assert.Throws<NotSupportedException>(() => ContextCoder.Train(new Unreadable<List<Sale>>(1, s_messages[0]), model));       // 2 回目の数えで失敗
        foreach (var target in new ContextModel[] { model, prior, item })
        {
            Assert.Null(typeof(ContextModel).GetField("_log", inside)!.GetValue(target));
            var texts = (List<TextModel>)typeof(ContextModel).GetField("_texts", inside)!.GetValue(target)!;
            Assert.All(texts, text => Assert.Null(typeof(TextModel).GetField("_uses", inside)!.GetValue(text)));
        }
    }

    [Fact]
    public void 深すぎる見本は例外になる()
    {
        var expected = Assert.ThrowsAny<Exception>(() => ContextCoder.Encode(Node.Chain(66), new NodeContext()));
        Assert.Equal(expected.Message, Assert.Throws(expected.GetType(), () => ContextCoder.Train([Node.Chain(65), Node.Chain(66)], new NodeContext())).Message);
        ContextCoder.Train([Node.Chain(65)], new NodeContext());
    }

    [Fact]
    public void 今のPriorが形に合わなくても学習し直せる()
    {
        // 表の宣言を変えた後に作り直すとき、古い Prior を読んで失敗してはいけない。
        byte[] expected = ContextCoder.Train(s_messages, NewModel());
        var model = new WithPrior { Bytes = expected[..^1] };
        Assert.Equal(expected, ContextCoder.Train(s_messages, model));
        Assert.Equal(0, model.Asked);
    }

    /// <summary>モデルが宣言していない表を、直接使う。</summary>
    private sealed class OwnTable : ContextModel<int>
    {
        private readonly SymbolModel _declared;
        public OwnTable() => _declared = Symbols(4);
        public override int Code<TC>(ref TC c, int v)
        {
            int first = _declared.Code(ref c, v & 3);
            var own = Cdf16.Uniform(8);
            var bit = BitModel.Uniform;
            int high = c.Symbol(v >> 3, ref own), middle = c.Bit(v >> 2 & 1, ref bit);
            return high << 3 | middle << 2 | first;
        }
    }

    [Fact]
    public void 宣言していない表の記号は数えない()
    {
        byte[] file = ContextCoder.Train([1 + 8 * 7, 1 + 8 * 6 + 4], new OwnTable());
        // 4 種類の表で、1 が 2 回。(回数 + 2 × 1/4) ÷ 4。
        int[] c = [4096, 24576, 28672];
        Assert.Equal([1, 0, 1, 0, 3, 3, .. c.SelectMany(x => new[] { (byte)x, (byte)(x >> 8) })], file);
    }

    // ---- 壊れたファイル ----

    [Fact]
    public void 壊れたファイルは例外になり元の状態を保つ()
    {
        byte[] file = ContextCoder.Train(s_messages, NewModel());
        byte[] other = ContextCoder.Train([Samples.Sales(300, seed: 5)], NewModel());
        var model = NewModel();
        model.LoadPrior(other);
        ulong before = model.Fingerprint;
        void Refuses(byte[] bytes)
        {
            Assert.Contains("事前学習のデータが、このモデルの形と合いません", Assert.Throws<InvalidDataException>(() => model.LoadPrior(bytes)).Message);
            Assert.Equal(before, model.Fingerprint);
        }
        for (int length = 0; length < file.Length; length += length < 300 ? 1 : 37) Refuses(file[..length]);
        Refuses(file[..^1]);
        Refuses([.. file, 0]);
        Assert.Equal(ContextCoder.Encode(s_messages[0], model), Loaded(other, s_messages[0]));
        var wrong = new ListContext<string?>(new WordContext(false));
        Assert.Throws<InvalidDataException>(() => wrong.LoadPrior(file));
        model.LoadPrior(file);                                                // 正しいものは、その後でも読める
        Assert.Equal(Loaded(file, s_messages[0]), ContextCoder.Encode(s_messages[0], model));

        static byte[] Loaded(byte[] bytes, List<Sale> message)
        {
            var fresh = NewModel();
            fresh.LoadPrior(bytes);
            return ContextCoder.Encode(message, fresh);
        }
    }

    [Fact]
    public void 値の範囲を1つずつ確かめる()
    {
        // 種類の表 2 個、2 値の表 1 個、文字列 0 項目。
        ModelSpec[] specs = [new('y', 2, 16), new('f', 1)];
        var model = new ScriptContext(specs, []);
        byte[] bit = [0, 128, 0];
        static byte[] Cells(params int[] c) => [(byte)c.Length, .. c.SelectMany(x => new[] { (byte)x, (byte)(x >> 8) })];
        void Reads(params byte[] bytes) => model.LoadPrior(bytes);
        void Refuses(string part, params byte[] bytes) => Assert.Contains(part, Assert.Throws<InvalidDataException>(() => model.LoadPrior(bytes)).Message);

        Reads([2, 1, 0, .. bit]);
        Reads([2, 1, 2, 0, 31, .. Cells(0, 0, 32768), 1, 0, .. Cells(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15), .. bit]);
        Reads([2, 1, 1, 1, 0, .. Cells(), .. bit]);
        Reads([2, 1, 0, 1, 0, 31]);
        Reads([2, 1, 0, 255, 255, 0]);
        Refuses("表の数", [3, 1, 0, .. bit]);
        Refuses("表の数", [2, 2, 0, .. bit, .. bit]);
        Refuses("表の数", [2, 1, 3, .. bit]);
        Refuses("表の番号", [2, 1, 1, 2, 0, .. Cells(), .. bit]);                                 // 番号が範囲外
        Refuses("表の番号", [2, 1, 2, 1, 0, .. Cells(), 1, 0, .. Cells(), .. bit]);
        Refuses("表の番号", [2, 1, 2, 0, 0, .. Cells(), 0, 0, .. Cells(), .. bit]);               // 同じ番号が 2 回
        Refuses("表の番号", [2, 1, 2, 1, 0, .. Cells(), 255, 255, 255, 255, 7, 0, .. Cells(), .. bit]);
        Refuses("範囲外", [2, 1, 1, 0, 32, .. Cells(), .. bit]);                                  // n が 32
        Refuses("範囲外", [2, 1, 1, 0, 0, .. Cells(5, 4), .. bit]);                               // 減る
        Refuses("範囲外", [2, 1, 1, 0, 0, .. Cells(32769), .. bit]);
        Refuses("範囲外", [2, 1, 1, 0, 0, .. Cells([.. Enumerable.Repeat(16, 16)]), .. bit]);                        // m が 16
        Refuses("範囲外", [2, 1, 0, 0, 0, 0]);                                                    // P0 が 0
        Refuses("範囲外", [2, 1, 0, 0, 128, 32]);
        Refuses("途中で切れて", [2, 1, 1, 0, 0, 2, 1, 0, 2]);
        Refuses("余分", [2, 1, 0, .. bit, 0]);
        Refuses("数が範囲外", [130, 128, 128, 128, 128, 0]);                                       // 6 バイト以上の可変長整数
        Refuses("数が範囲外", [255, 255, 255, 255, 15]);                                           // 2^32 − 1
        Reads([130, 0, 1, 0, .. bit]);                                                            // 長い書き方の 2。BinaryReader と同じく読む
    }

    [Fact]
    public void 文字列の間違いを断る()
    {
        ModelSpec[] specs = [new('t', 1)];
        var model = new ScriptContext(specs, []);
        byte[] head = SimplePrior.Write([specs], new SimpleState())[..^1];
        model.LoadPrior([.. head, 3, 1, 65, 0, 1, 66]);                                            // A、空、B
        void Refuses(string part, params byte[] words) => Assert.Contains(part, Assert.Throws<InvalidDataException>(() => model.LoadPrior([.. head, .. words])).Message);
        Refuses("2 回", 2, 1, 65, 1, 65);
        Refuses("2 回", 2, 0, 0);
        Refuses("UTF-8", 1, 1, 0xFF);
        Refuses("UTF-8", 1, 3, 0xED, 0xA0, 0x80);                                                 // 対になっていないサロゲートを、そのまま書いた形
        Refuses("途中で切れて", 2, 1, 65);
        Refuses("途中で切れて", 1, 5, 65);
        Refuses("途中で切れて");
        long before = GC.GetAllocatedBytesForCurrentThread();
        Refuses("途中で切れて", 255, 255, 255, 255, 7);                                            // 個数だけが大きい
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 2_000_000);
        Assert.Equal(3, model.CurrentStart().Words[0].Length);
    }

    [Fact]
    public void 無作為に壊したファイルで異常終了しない()
    {
        byte[] file = ContextCoder.Train(s_messages[..50], NewModel());
        var dice = new Samples.Dice(6);
        var model = NewModel();
        int refused = 0;
        for (int i = 0; i < 1500; i++)
        {
            byte[] broken = [.. file];
            for (int k = 1 + dice.Next(3); k > 0; k--) broken[dice.Next(dice.Chance(50) ? 200 : broken.Length)] = (byte)dice.Next(256);
            try { model.LoadPrior(broken); }
            catch (InvalidDataException) { refused++; continue; }
            // 読めたなら、その状態で書いて戻せる。どの記号の幅も 0 にならない。
            Assert.Equal(s_messages[i % 50], ContextCoder.Decode(ContextCoder.Encode(s_messages[i % 50], model), model));
        }
        Assert.InRange(refused, 100, 1500);
    }

    // ---- Prior ----

    private sealed class WithPrior : ListContext<Sale, SaleContext>
    {
        public required byte[] Bytes;
        public int Asked;
        protected override ReadOnlySpan<byte> Prior { get { Asked++; return Bytes; } }
    }

    [Fact]
    public void Priorを上書きすると始めから使われる()
    {
        var trained = NewModel();
        byte[] file = ContextCoder.Train(s_messages, trained);
        var model = new WithPrior { Bytes = file };
        Assert.Equal(trained.Fingerprint, model.Fingerprint);
        foreach (var message in s_messages[..5]) Assert.Equal(ContextCoder.Encode(message, trained), ContextCoder.Encode(message, model));
        Assert.Equal(1, model.Asked);                                         // 読込みは 1 回だけ
        // 空の Prior は、事前学習なしと同じ。
        Assert.Equal(NewModel().Fingerprint, new WithPrior { Bytes = [] }.Fingerprint);
        // LoadPrior で入れたものは、Prior より優先する。
        byte[] other = ContextCoder.Train([Samples.Sales(300, seed: 5)], trained);
        model = new WithPrior { Bytes = file };
        model.LoadPrior(other);
        Assert.Equal((trained.Fingerprint, 0), (model.Fingerprint, model.Asked));
    }

    [Fact]
    public void 壊れたPriorは2回目の呼出しも同じ例外になる()
    {
        byte[] file = ContextCoder.Train(s_messages, NewModel());
        var model = new WithPrior { Bytes = file[..^1] };
        byte[] bytes = ContextCoder.Encode(s_messages[0], NewModel());
        string message = Assert.Throws<InvalidDataException>(() => ContextCoder.Encode(s_messages[0], model)).Message;
        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(message, Assert.Throws<InvalidDataException>(() => ContextCoder.Encode(s_messages[0], model)).Message);
            Assert.Equal(message, Assert.Throws<InvalidDataException>(() => ContextCoder.Decode(bytes, model)).Message);
            Assert.Equal(message, Assert.Throws<InvalidDataException>(() => model.Fingerprint).Message);
            Assert.Equal(message, Assert.Throws<InvalidDataException>(() => ContextCoder.Measure(s_messages[0], model)).Message);
            Assert.Equal(message, Assert.Throws<InvalidDataException>(() => new ContextStreamWriter<List<Sale>>(new MemoryStream(), model)).Message);
        }
        // 子の Prior が壊れているときも同じ。
        var parent = new ListContext<List<Sale>>(model);
        for (int i = 0; i < 2; i++) Assert.Equal(message, Assert.Throws<InvalidDataException>(() => ContextCoder.Encode([s_messages[0]], parent)).Message);
    }

    private sealed class ParentPrior(ContextModel<List<Sale>> item, byte[] bytes) : ListContext<List<Sale>>(item)
    {
        protected override ReadOnlySpan<byte> Prior => bytes;
    }

    [Fact]
    public void 親に事前学習があれば子のものは使わない()
    {
        byte[] childFile = ContextCoder.Train(s_messages, NewModel());
        List<List<Sale>> message = s_messages[..2];

        // 親にはないので、子のものを使う。
        var child = new WithPrior { Bytes = childFile };
        var byChild = new ListContext<List<Sale>>(child);
        byte[] bytes = ContextCoder.Encode(message, byChild);
        Assert.Equal(1, child.Asked);
        var loadedChild = NewModel();
        loadedChild.LoadPrior(childFile);
        Assert.Equal(bytes, ContextCoder.Encode(message, new ListContext<List<Sale>>(loadedChild)));

        // 書く前に指紋だけを聞いても、子のものが入っている。
        Assert.Equal(new ListContext<List<Sale>>(loadedChild).Fingerprint, new ListContext<List<Sale>>(new WithPrior { Bytes = childFile }).Fingerprint);

        // 親にあるので、子の Prior は聞かれもしない。
        var trained = new ListContext<List<Sale>>(NewModel());
        byte[] parentFile = ContextCoder.Train([[Samples.Sales(300, seed: 5)]], trained);
        child = new WithPrior { Bytes = childFile };
        var byParent = new ParentPrior(child, parentFile);
        Assert.Equal(ContextCoder.Encode(message, trained), ContextCoder.Encode(message, byParent));
        Assert.Equal(0, child.Asked);
        Assert.Equal(trained.Fingerprint, byParent.Fingerprint);
        // 子を先に使っていても、親のものになる。
        child = new WithPrior { Bytes = childFile };
        ContextCoder.Encode(s_messages[0], child);
        Assert.Equal(ContextCoder.Encode(message, trained), ContextCoder.Encode(message, new ParentPrior(child, parentFile)));
    }

    // ---- Stream ----

    [Fact]
    public void 一覧で学習した結果をStreamの要素のモデルに入れられる()
    {
        byte[] file = ContextCoder.Train(s_messages, NewModel());
        SaleContext NewItem() { var item = new SaleContext(); new ListContext<Sale>(item).LoadPrior(file); return item; }
        var sales = s_messages.SelectMany(m => m).ToList();
        byte[] Write(SaleContext model, bool independent)
        {
            var stream = new MemoryStream();
            using var writer = new ContextStreamWriter<Sale>(stream, model, independent);
            foreach (var block in sales.Chunk(5)) writer.WriteBlock(block);
            writer.Complete();
            return stream.ToArray();
        }
        foreach (bool independent in new[] { false, true })
        {
            byte[] bytes = Write(NewItem(), independent);
            Assert.True(bytes.Length < Write(new SaleContext(), independent).Length);
            Assert.Equal(sales, StreamTests.Read(new MemoryStream(bytes), NewItem()));
            Assert.Contains("計画の中身が違います", Assert.Throws<InvalidDataException>(() => new ContextStreamReader<Sale>(new MemoryStream(bytes), new SaleContext())).Message);
        }
    }

    /// <summary>決まった回数だけ取り出せて、その次は例外になる見本。</summary>
    private sealed class Unreadable<T>(int times, params T[] items) : IReadOnlyCollection<T>
    {
        private int _asked;
        public int Count => items.Length;
        public IEnumerator<T> GetEnumerator()
        {
            foreach (var item in items) yield return item;
            if (++_asked > times) throw new NotSupportedException();
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public void Streamの途中で学習に失敗しても書き続けられない()
    {
        // 1 通も数えないうちに失敗しても、覚えた状態は始めに戻っている。続けて書くと、読む側とずれる。
        var item = new SaleContext();
        using var writer = new ContextStreamWriter<Sale>(new MemoryStream(), item);
        writer.WriteBlock(s_messages[0].ToArray());
        Assert.Throws<NotSupportedException>(() => ContextCoder.Train(new Unreadable<Sale>(0), item));
        Assert.Throws<InvalidOperationException>(() => writer.WriteBlock(s_messages[1].ToArray()));
    }

    [Fact]
    public void Streamの途中で読み込むと例外になる()
    {
        byte[] file = ContextCoder.Train(s_messages, NewModel());
        var item = new SaleContext();
        using var writer = new ContextStreamWriter<Sale>(new MemoryStream(), item);
        writer.WriteBlock([.. s_messages[0]]);
        new ListContext<Sale>(item).LoadPrior(file);
        Assert.Contains("ほかで使われました", Assert.Throws<InvalidOperationException>(() => writer.WriteBlock([.. s_messages[1]])).Message);
    }

    // ---- 自分自身を含む型、番号表 ----

    [Fact]
    public void 自分自身を含む型と番号表のあるモデルも学習できる()
    {
        var node = new NodeContext();
        ContextCoder.Train([.. Enumerable.Range(1, 30).Select(Node.Chain)], node);
        Check.RoundTrip(Node.Chain(12), node, (a, b) => System.Text.Json.JsonSerializer.Serialize(a) == System.Text.Json.JsonSerializer.Serialize(b));

        var shop = Shop.Make(30, 200);
        var customers = new CustomerContext();
        ContextCoder.Encode(shop.Customers, new ListContext<Customer>(customers));
        var places = new ShipToContext(customers.Ids);
        List<ShipTo>[] messages = [.. shop.Places.Chunk(4).Select(c => c.ToList())];
        var model = new ListContext<ShipTo>(places);
        int plain = messages.Sum(m => ContextCoder.Encode(m, model).Length);
        ContextCoder.Train(messages, model);
        Assert.True(messages.Sum(m => ContextCoder.Encode(m, model).Length) < plain);
        Assert.Equal(messages[3], ContextCoder.Decode(ContextCoder.Encode(messages[3], model), model));
    }
}
