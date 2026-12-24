using System.Runtime.CompilerServices;

namespace ContextEncDec;

/// <summary>1 通ごとに初期値へ戻すもの。</summary>
internal interface IResettable
{
    void Reset();
}

/// <summary>
/// 文脈の決め方と、学習の状態を持つモデルの土台。利用者は <see cref="ContextModel{T}"/> を継承する。
/// 複数のスレッドで同時に使わない。
/// </summary>
/// <remarks>表と、持ち越す値と、子のモデルは、コンストラクターの中で宣言する。</remarks>
public abstract class ContextModel
{
    private TableStore<Cdf16> _symbols = new();
    private TableStore<BitModel> _bits = new();
    private readonly List<IResettable> _kept = [];
    private readonly List<ContextModel> _children = [];
    private bool _sealed;
    private CallLog? _log;           // Verify のときだけ使う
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
        return Kept(new TextModel(this, Symbols(4, contexts), Integer(contexts), Integer(),
            DeclareSymbols(256, 16), DeclareSymbols(4096, 16), repeats ? Flag(TextModel.HitContexts) : default, repeats));
    }

    /// <summary>0〜件数−1 の番号の表を宣言する。</summary>
    /// <param name="style">書き方。</param>
    /// <param name="contexts">文脈の数。</param>
    /// <param name="learnedBits">偏りを学ぶ、上のけた数(1〜16)。<see cref="NumberStyle.Runs"/> と <see cref="NumberStyle.Frequent"/> で使う。</param>
    protected NumberModel Number(NumberStyle style = NumberStyle.Runs, int contexts = 1, int learnedBits = 12)
    {
        if (!Enum.IsDefined(style)) throw new ArgumentOutOfRangeException(nameof(style), style, "知らない書き方です。");
        if (learnedBits is < 1 or > 16) throw new ArgumentOutOfRangeException(nameof(learnedBits), learnedBits, "学ぶけた数は 1〜16 にしてください。");
        CheckDeclaration(contexts);
        return Kept(new NumberModel(style, contexts, learnedBits,
            style == NumberStyle.Runs ? Symbols(3, checked(contexts * NumberModel.Moves)) : default,
            style is NumberStyle.Runs or NumberStyle.Frequent ? Flag(checked(contexts * (1 << learnedBits))) : default,
            style == NumberStyle.Ascending ? Integer(checked(contexts * NumberModel.Moves)) : default));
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

    // ---- 計画 ----

    /// <summary>計画の番号(1〜252)。項目、順番、文脈のどれを変えたときも、必ず増やす。</summary>
    public virtual byte Plan => 1;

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

    /// <summary>1 通の始まりの状態へ戻す。前回が例外で終わっていてもよい。</summary>
    public void Reset()
    {
        if (!_sealed) Seal();
        _symbols.Reset();
        _bits.Reset();
        foreach (var kept in _kept) kept.Reset();
        foreach (var child in _children) child.Reset();
        OnReset();
    }

    /// <summary><see cref="Keep{T}"/> で表せない持ち越しを使うときだけ上書きし、初期値へ戻す。</summary>
    protected virtual void OnReset() { }

    private void Seal()
    {
        if (Plan is 0 or > 252) throw new InvalidOperationException($"計画番号 {Plan} は使えません。1〜252 にしてください。");
        _symbols.Seal();
        _bits.Seal();
        _sealed = true;
    }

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
    internal void SetLog(CallLog? log)
    {
        _log = log;
        _logNumber = log?.NextModel() ?? 0;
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
}
