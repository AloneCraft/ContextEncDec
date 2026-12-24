using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace ContextEncDec;

/// <summary>1 通ごとに初期値へ戻すもの。</summary>
internal interface IResettable
{
    void Reset();

    /// <summary>作業用に広がった領域の大きさ(バイト)。使い回しをやめるかどうかの目安にする。</summary>
    long WorkBytes { get; }
}

/// <summary>
/// 文脈の決め方と、学習の状態を持つモデルの土台。利用者は <see cref="ContextModel{T}"/> を継承する。
/// 複数のスレッドで同時に使わない。
/// </summary>
/// <remarks>表と、持ち越す値と、子のモデルは、コンストラクターの中で宣言する。</remarks>
public abstract class ContextModel
{
    internal const int MaxPlan = 252;

    private TableStore<Cdf16> _symbols = new();
    private TableStore<BitModel> _bits = new();
    private readonly List<IResettable> _kept = [];
    private readonly List<TextModel> _texts = [];
    private readonly List<ContextModel> _children = [];
    private bool _sealed, _ready, _hasKeys;        // _ready は、Prior の読込みが済んだこと
    private long _generation;        // 初期化した回数
    private TableLog? _log;          // Verify と Train のときだけ使う
    private int _logNumber;

    /// <summary>モデルを作る。</summary>
    // 自分と同じ型をコンストラクターで作ると、組立てが終わらない。プロセスが落ちる前に例外にする。
    protected ContextModel() => RuntimeHelpers.EnsureSufficientExecutionStack();

    // ---- 宣言 ----

    /// <summary>種類が決まっている値(enum など)の表を宣言する。</summary>
    /// <param name="symbols">種類の数(1〜256)。</param>
    /// <param name="contexts">文脈の数。</param>
    protected SymbolModel Symbols(int symbols, int contexts = 1)
    {
        if (symbols is < 1 or > 256) throw new ArgumentOutOfRangeException(nameof(symbols), symbols, "種類の数は 1〜256 にしてください。");
        CheckDeclaration(contexts);
        if (symbols <= 16) return new SymbolModel(this, symbols, contexts, DeclareSymbols(contexts, symbols), -1);
        int high = DeclareSymbols(contexts, (symbols + 15) / 16);
        return new SymbolModel(this, symbols, contexts, high, DeclareSymbols(checked(contexts * 16), 16));
    }

    /// <summary><c>bool</c> や有無の表を宣言する。</summary>
    /// <param name="contexts">文脈の数。</param>
    protected FlagModel Flag(int contexts = 1)
    {
        CheckDeclaration(contexts);
        return new FlagModel(this, contexts, _bits.Declare(contexts, BitModel.Uniform));
    }

    /// <summary>整数の表を宣言する。</summary>
    /// <param name="contexts">文脈の数。</param>
    protected IntModel Integer(int contexts = 1)
    {
        CheckDeclaration(contexts);
        int length = DeclareSymbols(checked(contexts * IntModel.MaxSteps), 16), lead = _symbols.Count;
        // けた数ごとに 1 個。出る記号の種類は、先頭の 1 に続く最大 4 ビットの分だけある。
        for (int digits = 0; digits <= 64; digits++) DeclareSymbols(1, 1 << Math.Clamp(digits - 1, 0, 4));
        return new IntModel(this, contexts, length, lead);
    }

    /// <summary>文字列の表を宣言する。</summary>
    /// <param name="contexts">文脈の数。</param>
    /// <param name="repeats">前に出た並びから、次の 1 バイトを予想する。長い文字列やパスに向く。</param>
    protected TextModel Text(int contexts = 1, bool repeats = false)
    {
        CheckDeclaration(contexts);
        var text = Kept(new TextModel(Symbols(4, contexts), Integer(contexts), Integer(), DeclareContent(repeats)));
        _texts.Add(text);
        return text;
    }

    private ByteCoding DeclareContent(bool repeats) =>
        new(this, DeclareSymbols(256, 16), DeclareSymbols(4096, 16), repeats ? Flag(ByteCoding.HitContexts) : default, repeats);

    /// <summary>0〜件数−1 の番号の表を宣言する。</summary>
    /// <param name="style">書き方。</param>
    /// <param name="contexts">文脈の数。</param>
    /// <param name="learnedBits">偏りを学ぶ、上のけた数(1〜16)。<see cref="NumberStyle.Runs"/>、<see cref="NumberStyle.Frequent"/>、<see cref="NumberStyle.Follow"/> で使う。</param>
    protected NumberModel Number(NumberStyle style = NumberStyle.Runs, int contexts = 1, int learnedBits = 12)
    {
        if (!Enum.IsDefined(style)) throw new ArgumentOutOfRangeException(nameof(style), style, "知らない書き方です。");
        if (learnedBits is < 1 or > 16) throw new ArgumentOutOfRangeException(nameof(learnedBits), learnedBits, "学ぶけた数は 1〜16 にしてください。");
        CheckDeclaration(contexts);
        if (style == NumberStyle.Follow && contexts != 1) throw new ArgumentOutOfRangeException(nameof(contexts), contexts, "Follow の文脈は 1 つだけです。");
        return Kept(new NumberModel(style, contexts, learnedBits,
            style == NumberStyle.Runs ? Symbols(3, checked(contexts * NumberModel.Moves)) : default,
            style == NumberStyle.Follow ? Flag(NumberModel.FollowHits) : default,
            style is NumberStyle.Runs or NumberStyle.Frequent or NumberStyle.Follow ? Flag(checked(contexts * (1 << learnedBits))) : default,
            style == NumberStyle.Ascending ? Integer(checked(contexts * NumberModel.Moves)) : default));
    }

    /// <summary>
    /// 書いたキーの番号表を宣言する。親を書くモデルが持ち、子は <see cref="Reference"/> で番号を書く。
    /// このモデルを初期化したときだけ、空に戻る。
    /// </summary>
    /// <param name="capacity">件数の上限。超えたら例外にする。信頼できない相手のデータを読むなら、小さくする。</param>
    /// <param name="comparer">キーの比べ方。等しいとみなすキーは、中身も同じでなければならない。</param>
    protected KeyNumbers<TKey> Keys<TKey>(int capacity = 1048576, IEqualityComparer<TKey>? comparer = null) where TKey : notnull
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        CheckDeclaration(1);
        _hasKeys = true;
        return Kept(new KeyNumbers<TKey>(capacity, comparer));
    }

    /// <summary>残り回数による番号の書き方を宣言する。</summary>
    protected CountModel Counts()
    {
        CheckDeclaration(1);
        return Kept(new CountModel(Flag(), Integer()));
    }

    /// <summary>小さい順に並んだ文字列の書き方を宣言する。</summary>
    /// <param name="repeats">前に出た並びから、次の 1 バイトを予想する。短い一覧では、かえって大きくなることがある。</param>
    protected SortedTextModel SortedText(bool repeats = false)
    {
        CheckDeclaration(1);
        return Kept(new SortedTextModel(Integer(), Integer(), DeclareContent(repeats)));
    }

    /// <summary>親のキーを番号で書く表を宣言する。</summary>
    /// <param name="keys">先に書いた親の番号表。</param>
    /// <param name="style">番号の書き方。</param>
    /// <param name="contexts">文脈の数。</param>
    /// <param name="learnedBits">偏りを学ぶ、上のけた数(1〜16)。</param>
    protected ReferenceModel<TKey> Reference<TKey>(IKeyNumbers<TKey> keys, NumberStyle style = NumberStyle.Runs, int contexts = 1, int learnedBits = 12) where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(keys);
        CheckDeclaration(contexts);
        return Kept(new ReferenceModel<TKey>(keys, Integer(), Flag(contexts), Number(style, contexts, learnedBits)));
    }

    /// <summary>
    /// 中で使うモデルを登録する。初期化が子にも届くようになる。同じモデルの登録は 1 回だけにし、2 つの項目では <c>Code</c> を 2 回呼ぶ。
    /// 自分自身を含む型では、登録せずに <see cref="Nested{TC, T}"/> を使う。
    /// </summary>
    protected TModel Child<TModel>(TModel model) where TModel : ContextModel
    {
        ArgumentNullException.ThrowIfNull(model);
        CheckDeclaration(1);
        if (ReferenceEquals(model, this)) throw new ArgumentException("自分自身は Child に渡せません。Nested(ref c, this, value) を使ってください。", nameof(model));
        if (_children.Contains(model)) throw new ArgumentException("同じモデルは 1 回だけ登録してください。2 つの項目で使うときは、Code を 2 回呼びます。", nameof(model));
        _children.Add(model);
        return model;
    }

    /// <summary>次のレコードへ持ち越す値を宣言する。1 通ごとに、自動で初期値へ戻る。</summary>
    /// <param name="initial">1 通の最初の値。</param>
    protected Kept<T> Keep<T>(T initial)
    {
        CheckDeclaration(1);
        return Kept(new Kept<T>(initial));
    }

    /// <summary>鍵ごとに覚える値を宣言する。1 通ごとに、自動で空へ戻る。</summary>
    /// <param name="capacity">覚える鍵の数。新しい鍵を足して超えたら、その 1 件だけを残してすべて忘れる。</param>
    protected KeptMap<TKey, TVal> KeepMap<TKey, TVal>(int capacity = 65536) where TKey : notnull
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        CheckDeclaration(1);
        return Kept(new KeptMap<TKey, TVal>(capacity));
    }

    private int DeclareSymbols(int count, int symbols) => _symbols.Declare(count, Cdf16.Uniform(symbols));

    private T Kept<T>(T item) where T : IResettable { _kept.Add(item); return item; }

    private void CheckDeclaration(int contexts)
    {
        if (_sealed) throw new InvalidOperationException("宣言は、コンストラクターの中で行ってください。");
        if (contexts < 1) throw new ArgumentOutOfRangeException(nameof(contexts), contexts, "文脈の数は 1 以上にしてください。");
    }

    // ---- Code の中で使う ----

    /// <summary>自分自身を含む型(木など)の子を書く。深さを数え、上限(既定は 64)を超えたら例外にする。</summary>
    protected static T Nested<TC, T>(ref TC c, ContextModel<T> model, T value) where TC : struct, IContextCoder, allows ref struct
    {
        c.Enter();
        T result = model.Code(ref c, value);
        c.Exit();
        return result;
    }

    /// <summary>0〜<paramref name="max"/> の値を、どれも同じ出やすさで書く。学習しない。</summary>
    /// <param name="c">符号化器か復号器。</param>
    /// <param name="value">書く値。</param>
    /// <param name="max">最大の値。読む側も、同じ値を先に知っていること。</param>
    protected static ulong Within<TC>(ref TC c, ulong value, ulong max) where TC : struct, IContextCoder, allows ref struct
    {
        const int FirstBits = 30;
        if (!TC.IsDecoding && value > max) Throw.BadCall(false, $"値 {value} が、最大の {max} を超えています。");
        ulong result = 0;
        while (max != 0)
        {
            int rest = Math.Max(0, 64 - BitOperations.LeadingZeroCount(max) - FirstBits);
            uint top = (uint)(max >> rest);
            uint high = c.Uniform((uint)(value >> rest), top + 1);
            result |= (ulong)high << rest;
            ulong mask = (1UL << rest) - 1;
            if (high != top)
            {
                // 下のけたは、どの値でも最大を超えない。上から 16 ビットずつ、そのまま書く。
                while (rest > 0)
                {
                    int bits = Math.Min(rest, 16);
                    rest -= bits;
                    result |= (ulong)c.Raw((uint)(value >> rest) & (1u << bits) - 1, bits) << rest;
                }
                break;
            }
            value &= mask;
            max &= mask;
        }
        return result;
    }

    // ---- 計画 ----

    /// <summary>計画の番号(1〜252)。項目、順番、文脈のどれを変えたときも、必ず増やす。</summary>
    public virtual byte Plan => 1;

    /// <summary>
    /// 計画の番号、表の形、出発点から作る 8 バイトの値(仕様書 8.4 節)。Stream の見出しに入り、番号の増やし忘れの多くを見つける。
    /// <c>Code</c> の中だけを変えた場合は変わらない。読んでも、学習の状態は変わらない。
    /// </summary>
    public virtual ulong Fingerprint
    {
        get
        {
            if (!_ready) Prepare();
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            AddFingerprint(hash);
            return BinaryPrimitives.ReadUInt64LittleEndian(hash.GetHashAndReset());
        }
    }

    private void AddFingerprint(IncrementalHash hash)
    {
        Span<byte> head = stackalloc byte[12];
        head.Clear();
        head[0] = Plan;
        BinaryPrimitives.WriteInt32LittleEndian(head[4..], _symbols.Count);
        BinaryPrimitives.WriteInt32LittleEndian(head[8..], _bits.Count);
        hash.AppendData(head);
        AddNumbers(hash, MemoryMarshal.Cast<Cdf16, ushort>(_symbols.Start));       // 累積値 15 個と学習回数
        AddNumbers(hash, MemoryMarshal.Cast<BitModel, ushort>(_bits.Start));       // 確率と学習回数
        foreach (var text in _texts)
            foreach (string word in text.Fixed) hash.AppendData(Encoding.Unicode.GetBytes(word + '\0'));
        foreach (var child in _children) child.AddFingerprint(hash);
    }

    private static void AddNumbers(IncrementalHash hash, ReadOnlySpan<ushort> numbers)
    {
        if (BitConverter.IsLittleEndian) { hash.AppendData(MemoryMarshal.AsBytes(numbers)); return; }
        var swapped = new ushort[numbers.Length];
        BinaryPrimitives.ReverseEndianness(numbers, swapped);
        hash.AppendData(MemoryMarshal.AsBytes<ushort>(swapped));
    }

    /// <summary>読むときの上限。信頼できない相手のデータを読むなら、小さくする。</summary>
    public virtual ContextLimits Limits => default;

    // ---- 状態 ----

    /// <summary>確率表の大きさ(バイト)。子の分も含む。実際のメモリは、出発点の写しがあるので、この約 2 倍になる。</summary>
    public int StateBytes
    {
        get
        {
            int bytes = _symbols.Count * 32 + _bits.Count * 4;
            foreach (var child in _children) bytes += child.StateBytes;
            return bytes;
        }
    }

    /// <summary>自分か、登録した子が、番号表(<see cref="Keys"/>)を持つ。</summary>
    internal bool HasOwnKeys => _hasKeys || _children.Exists(child => child.HasOwnKeys);

    /// <summary>初期化した回数の合計。使っている間に、ほかで初期化されたことに気づくために使う。</summary>
    internal long Generation
    {
        get
        {
            long sum = _generation;
            foreach (var child in _children) sum += child.Generation;
            return sum;
        }
    }

    /// <summary>作業用に広がった領域の大きさの合計(バイト)。確率表は含まない。</summary>
    internal long WorkBytes
    {
        get
        {
            long sum = 0;
            foreach (var kept in _kept) sum += kept.WorkBytes;
            foreach (var child in _children) sum += child.WorkBytes;
            return sum;
        }
    }

    /// <summary>1 通の始まりの状態へ戻す。前回が例外で終わっていてもよい。</summary>
    public void Reset()
    {
        if (!_ready) Prepare();
        _generation++;
        _symbols.Reset();
        _bits.Reset();
        foreach (var kept in _kept) kept.Reset();
        foreach (var child in _children) child.Reset();
        OnReset();
    }

    /// <summary><see cref="Keep{T}"/> で表せない持ち越しを使うときだけ上書きし、初期値へ戻す。</summary>
    protected virtual void OnReset() { }

    /// <summary>宣言を締め切る。子の分も行う。</summary>
    private void Seal()
    {
        foreach (var child in _children) child.Seal();
        if (_sealed) return;
        if (Plan is 0 or > MaxPlan) throw new InvalidOperationException($"計画番号 {Plan} は使えません。1〜{MaxPlan} にしてください。");
        _symbols.Seal();
        _bits.Seal();
        _sealed = true;
    }

    // ---- 事前学習 ----

    /// <summary>
    /// 事前学習の結果(<see cref="ContextCoder.Train"/> の戻り値)。上書きすると、MemoryPack や ApexPack の中でも使われる。
    /// 足したときも作り直したときも、必ず <see cref="Plan"/> を増やす。子として登録されたときは、親に事前学習があれば使われない。
    /// </summary>
    protected virtual ReadOnlySpan<byte> Prior => default;

    /// <summary>
    /// 事前学習の結果を読み込み、1 通の始まりの状態にする。作ったときと同じ形のモデルでしか読めない。
    /// 失敗したら <see cref="InvalidDataException"/> で知らせ、呼ぶ前の状態を保つ。
    /// </summary>
    /// <param name="bytes"><see cref="ContextCoder.Train"/> の戻り値。</param>
    public void LoadPrior(ReadOnlySpan<byte> bytes)
    {
        SetStart(PriorFile.Read(bytes, InitialState()));
        Reset();
    }

    // 失敗したら _ready にならないので、次に使おうとしたときも同じ例外になる。学習なしのまま書き始めると、相手が別の値を読む。
    private void Prepare()
    {
        var prior = Prior;
        if (!prior.IsEmpty)
        {
            SetStart(PriorFile.Read(prior, InitialState()));
            return;
        }
        Seal();
        foreach (var child in _children) if (!child._ready) child.Prepare();
        _ready = true;
    }

    /// <summary>宣言したときの状態。事前学習は入らない。</summary>
    internal StartState InitialState()
    {
        Seal();
        return new StartState(_symbols.Initial(), _bits.Initial(), [.. _texts.Select(_ => Array.Empty<string>())], [.. _children.Select(child => child.InitialState())]);
    }

    /// <summary>今の、1 通の始まりの状態。</summary>
    internal StartState CurrentStart()
    {
        Seal();
        return new StartState(_symbols.CurrentStart(), _bits.CurrentStart(), [.. _texts.Select(text => text.Fixed)], [.. _children.Select(child => child.CurrentStart())]) { Ready = _ready };
    }

    /// <summary>1 通の始まりの状態を入れ替える。途中で失敗することはない。</summary>
    internal void SetStart(StartState state)
    {
        _symbols.SetStart(state.Symbols);
        _bits.SetStart(state.Bits);
        for (int i = 0; i < _texts.Count; i++) _texts[i].SetFixed(state.Words[i]);
        for (int i = 0; i < _children.Count; i++) _children[i].SetStart(state.Children[i]);
        _generation++;                       // 使っている途中の Stream に気づかせる
        _ready = state.Ready;
    }

    /// <summary>見本の文字列の出た回数を、数え始めるか、終える。</summary>
    internal void CountWords(bool on)
    {
        foreach (var text in _texts) text.CountUses(on);
        foreach (var child in _children) child.CountWords(on);
    }

    /// <summary><paramref name="state"/> に、数えた中から選んだ固定の文字列を足す。</summary>
    internal StartState WithFrequentWords(StartState state, int minimumCount) =>
        new(state.Symbols, state.Bits, [.. _texts.Select(text => text.ChooseFixed(minimumCount))],
            [.. _children.Select((child, i) => child.WithFrequentWords(state.Children[i], minimumCount))]);

    // ---- 表 ----

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ref Cdf16 SymbolTable(int i)
    {
        _log?.AddTable(_logNumber, bit: false, i);
        return ref _symbols.At(i);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ref BitModel BitTable(int i)
    {
        _log?.AddTable(_logNumber, bit: true, i);
        return ref _bits.At(i);
    }

    /// <summary>使った表の記録を始める。null なら終える。</summary>
    internal void SetLog(TableLog? log)
    {
        _log = log;
        _logNumber = log?.NextModel(_symbols.Count, _bits.Count) ?? 0;
        foreach (var child in _children) child.SetLog(log);
    }
}

/// <summary>1 つの型の文脈の書き方。継承して <see cref="Code"/> を 1 つ書く。</summary>
/// <typeparam name="T">縮める型。</typeparam>
public abstract class ContextModel<T> : ContextModel
{
    /// <summary>
    /// 符号化と復号の両方を行う。文脈、差の基準、覚える値は、値モデルの <c>Code</c> が返した値だけで決める。
    /// </summary>
    /// <param name="c">符号化器か復号器。</param>
    /// <param name="value">書く値。復号のときは、中身が空の見本(<see cref="ContextCoder.Blank{T}"/>)で、使ってはいけない。</param>
    /// <returns>符号化なら <paramref name="value"/>、復号なら読み取った値。</returns>
    public abstract T Code<TC>(ref TC c, T value) where TC : struct, IContextCoder, allows ref struct;

    /// <summary>古い計画で書いたデータを読むモデルを返す。読めない番号なら null。</summary>
    public virtual ContextModel<T>? ForPlan(byte plan) => null;

    /// <summary>データに書かれた番号の計画を読むモデルを選ぶ。</summary>
    internal ContextModel<T> Select(byte plan)
    {
        if (plan is 0 or > MaxPlan) Throw.Corrupt($"計画番号 {plan} は使えません。");
        if (plan == Plan) return this;
        var old = ForPlan(plan) ?? throw new InvalidDataException($"計画 {plan} のデータを読むモデルがありません。");
        if (old.Plan != plan) throw new InvalidOperationException($"ForPlan({plan}) が、計画 {old.Plan} のモデルを返しました。");
        return old;
    }
}
