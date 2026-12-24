using System.Buffers;
using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Unicode;

namespace ContextEncDec;

/// <summary>1 つの型の「文脈の決め方」と「学習状態」。スレッドをまたいで同時に使わない。</summary>
public abstract class ContextModel
{
    private Cdf16[] _live = new Cdf16[16], _prior = [];
    private BitModel[] _bits = new BitModel[4], _bitsPrior = [];
    private int[] _touched = []; private int _touchedCount, _count, _bitCount;
    private readonly List<TextModel> _texts = [];
    private readonly List<ContextModel> _children = [];
    private readonly List<KeptBase> _kept = [];
    private Cdf16[] _initial = []; private BitModel[] _bitsInitial = [];      // 宣言したときの分布
    private bool _declared, _ready; private long _resets;

    // 自分と同じ型を Child に渡すと、組立てが終わらない。プロセスが落ちる前に例外にする。
    protected ContextModel() => RuntimeHelpers.EnsureSufficientExecutionStack();

    // ---- 値モデルの宣言(コンストラクターで呼ぶ) ----
    protected SymbolModel Symbols(int symbols, int contexts = 1)
    {
        if (symbols is < 1 or > 256) throw new ArgumentOutOfRangeException(nameof(symbols));
        bool small = symbols <= 16;
        return new SymbolModel(this, symbols, contexts, Allocate(contexts, small ? symbols : (symbols + 15) / 16), small ? -1 : Allocate(contexts * 16, 16));
    }
    protected FlagModel Flag(int contexts = 1)
    {
        int at = _bitCount; _bitCount += contexts;
        if (_bits.Length < _bitCount) Array.Resize(ref _bits, Math.Max(_bitCount, _bits.Length * 2));
        _bits.AsSpan(at, contexts).Fill(BitModel.Uniform);
        return new FlagModel(this, contexts, at);
    }
    protected IntModel Integer(int contexts = 1)
    {
        int length = Allocate(contexts * 5, 16), top = _count;
        for (int len = 0; len <= 64; len++) Allocate(1, 1 << Math.Clamp(len - 1, 0, 4));      // 実際に出る種類の数で始める
        return new(this, contexts, length, top);
    }
    protected TextModel Text(int contexts = 1, bool repeats = false)
    {
        var t = new TextModel(this, Symbols(4, contexts), Integer(contexts), Integer(), Allocate(256, 16), Allocate(4096, 16), repeats ? Flag(32) : default, repeats);
        _texts.Add(t);
        return t;
    }
    protected TModel Child<TModel>(TModel model) where TModel : ContextModel
    {
        if (ReferenceEquals(model, this)) throw new ArgumentException("自分自身は Child に渡せません。Nested(ref c, this, value) を使ってください。");
        if (_children.Contains(model)) throw new ArgumentException("同じモデルは 1 回だけ登録してください。2 つの項目で使うときは、Code を 2 回呼びます。");
        _children.Add(model);
        return model;
    }

    // ---- 次のレコードへ持ち越す値 ----
    /// <summary>持ち越す値を 1 つ登録する。Reset のたびに初期値へ自動で戻る。</summary>
    protected Kept<T> Keep<T>(T initial) { var k = new Kept<T>(initial); _kept.Add(k); return k; }
    /// <summary>鍵ごとの前回値。Reset のたびに空になる。容量に達したら、すべて忘れてやり直す。</summary>
    protected KeptMap<TKey, TValue> KeepMap<TKey, TValue>(int capacity = 65536) where TKey : notnull { var k = new KeptMap<TKey, TValue>(capacity); _kept.Add(k); return k; }

    protected NumberModel Number(NumberStyle style = NumberStyle.Runs, int contexts = 1, int learnedBits = 12)
    {
        if (learnedBits is < 1 or > 16) throw new ArgumentOutOfRangeException(nameof(learnedBits));
        var m = new NumberModel(style, contexts, learnedBits,
            style == NumberStyle.Runs ? Symbols(3, contexts * 3) : default,
            style is NumberStyle.Runs or NumberStyle.Frequent ? Flag(contexts << learnedBits) : default,
            style == NumberStyle.Ascending ? Integer(contexts * 3) : default);
        _kept.Add(m); return m;
    }
    protected KeyNumbers<TKey> Keys<TKey>(int capacity = 1 << 20, IEqualityComparer<TKey>? comparer = null) where TKey : notnull { var k = new KeyNumbers<TKey>(capacity, comparer); _kept.Add(k); return k; }
    protected ReferenceModel<TKey> Reference<TKey>(IKeyNumbers<TKey> keys, NumberStyle style = NumberStyle.Runs, int contexts = 1, int learnedBits = 12) where TKey : notnull
    { var r = new ReferenceModel<TKey>(keys, Integer(), Flag(contexts), Number(style, contexts, learnedBits)); _kept.Add(r); return r; }

    /// <summary>同じ型を含む型(木など)で、深さを数えながら子を書く。</summary>
    protected static T Nested<TCoder, T>(ref TCoder c, ContextModel<T> model, T value) where TCoder : struct, IContextCoder, allows ref struct
    {
        c.Enter();
        T v = model.Code(ref c, value);
        c.Exit();
        return v;
    }

    // ---- 計画 ----
    /// <summary>計画番号(1〜252)。項目・順序・文脈・事前学習のどれかを変えたら、必ず増やす。</summary>
    public virtual byte Plan => 1;
    /// <summary>Train が返したバイト列。上書きすると、組込みでも事前学習が使われる。</summary>
    protected virtual ReadOnlySpan<byte> Prior => default;
    public virtual ContextLimits Limits => default;
    /// <summary>計画番号・表の形・事前学習から作る 8 バイトの指紋。番号の増やし忘れの多くを見つけられる。</summary>
    public virtual ulong Fingerprint
    {
        get
        {
            if (!_ready) Prepare();                                       // 学習の状態は変えない
            using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            AddShape(h);
            return BinaryPrimitives.ReadUInt64LittleEndian(h.GetHashAndReset());
        }
    }
    private void AddShape(IncrementalHash h)
    {
        Span<byte> b = stackalloc byte[12];
        b[0] = Plan; BinaryPrimitives.WriteInt32LittleEndian(b[4..], _count); BinaryPrimitives.WriteInt32LittleEndian(b[8..], _bitCount);
        h.AppendData(b); h.AppendData(MemoryMarshal.AsBytes(_prior.AsSpan())); h.AppendData(MemoryMarshal.AsBytes(_bitsPrior.AsSpan()));
        foreach (var t in _texts) t.AddTo(h);
        foreach (var c in _children) c.AddShape(h);
    }

    // ---- 状態 ----
    private int Allocate(int n, int symbols)
    {
        if (_declared) throw new InvalidOperationException("値モデルは、コンストラクターの中で宣言してください。");
        int at = _count; _count += n;
        if (_live.Length < _count) Array.Resize(ref _live, Math.Max(_count, _live.Length * 2));
        _live.AsSpan(at, n).Fill(Cdf16.Uniform(symbols));
        return at;
    }

    /// <summary>検査用。使った表の番号の並びを記録する(通常は null で、比較 1 回だけの費用)。</summary>
    internal List<int>? Trace { get => _trace; set { _trace = value; foreach (var c in _children) c.Trace = value; } }
    private List<int>? _trace;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ref Cdf16 At(int i)
    {
        if (_trace is not null) Note(i);
        int n = _touchedCount; var log = _touched;
        if ((uint)n < (uint)log.Length) { log[n] = i; _touchedCount = n + 1; }
        return ref _live[i];
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ref BitModel BitAt(int i) { if (_trace is not null) Note(~i); return ref _bits[i]; }
    private void Note(int i) { if (t_counting) { t_owner = this; t_index = i; } else _trace!.Add(i); }

    internal virtual long WorkBytes { get { long n = 0; foreach (var t in _texts) n += t.WorkBytes; foreach (var k in _kept) n += k.WorkBytes; foreach (var c in _children) n += c.WorkBytes; return n; } }
    /// 初期化された回数の合計。書込み中のモデルが、ほかで使われたことに気づくために使う。
    internal long Resets { get { long n = _resets; foreach (var c in _children) n += c.Resets; return n; } }
    public int StateBytes => _count * 32 + _bitCount * 4 + _children.Sum(c => c.StateBytes);

    /// <summary>出発点へ戻す。前回触った表だけを戻すので、費用は大きさではなく使った量に比例する。</summary>
    public void Reset()
    {
        if (!_ready) Prepare();
        _resets++;
        if (_touchedCount < _touched.Length) foreach (int i in _touched.AsSpan(0, _touchedCount)) _live[i] = _prior[i];
        else _prior.CopyTo(_live, 0);
        _touchedCount = 0; _bitsPrior.CopyTo(_bits, 0);
        foreach (var t in _texts) t.Reset();
        foreach (var k in _kept) k.Reset();
        foreach (var c in _children) c.Reset();
        OnReset();
    }
    /// <summary>Keep で表せない持ち越しを使うときだけ上書きし、初期値に戻す。</summary>
    protected virtual void OnReset() { }

    private void Prepare()
    {
        if (Plan is 0 or > 252) throw new InvalidOperationException($"計画番号 {Plan} は使えません。1〜252 にしてください。");
        if (!_declared) { Array.Resize(ref _live, _count); Array.Resize(ref _bits, _bitCount); _initial = _live.AsSpan().ToArray(); _bitsInitial = _bits.AsSpan().ToArray(); _declared = true; Snapshot(); }
        foreach (var c in _children) if (!c._ready) c.Prepare();
        if (!Prior.IsEmpty) Apply(Prior);                                 // 失敗したら _ready にならず、次の呼出しでも同じ例外になる
        _ready = true;
    }
    /// 宣言したときの状態に戻す。前の事前学習を残さない。
    private void ToInitial() { _initial.CopyTo(_live, 0); _bitsInitial.CopyTo(_bits, 0); Snapshot(); foreach (var t in _texts) t.SetWords([]); foreach (var c in _children) c.ToInitial(); }
    private void Snapshot()
    {
        _prior = _live.AsSpan().ToArray(); _bitsPrior = _bits.AsSpan().ToArray();
        _touched = new int[Math.Max(64, _count / 4)]; _touchedCount = 0;
    }

    // ---- 事前学習 ----
    [ThreadStatic] private static bool t_counting; [ThreadStatic] private static ContextModel? t_owner; [ThreadStatic] private static int t_index;
    private int[] _counts = [], _bitCounts = [];
    internal static void CountSymbol(int s) => t_owner!._counts[t_index * 16 + s]++;
    internal static void CountBit(int b) => t_owner!._bitCounts[~t_index * 2 + b]++;

    /// <summary>本番と同じ単位で初期化しながら見本を流し、出た回数を数える。</summary>
    internal void Count(Action run)
    {
        BeginCount(); Trace = []; t_counting = true;
        try { run(); } finally { t_counting = false; t_owner = null; Trace = null; }
    }
    private void BeginCount() { _counts = new int[_count * 16]; _bitCounts = new int[_bitCount * 2]; foreach (var t in _texts) t.Uses.Clear(); foreach (var c in _children) c.BeginCount(); }
    internal void AdoptWords(int minimum) { foreach (var t in _texts) t.Adopt(minimum); foreach (var c in _children) c.AdoptWords(minimum); }
    internal void AdoptCounts(int confidence)
    {
        const double Mix = 2;                                      // 初期の分布を 2 回分だけ混ぜる
        for (int i = 0; i < _count; i++)
        {
            var k = _counts.AsSpan(i * 16, 16); long total = 0; foreach (int x in k) total += x;
            if (total == 0) continue;
            ref var c = ref _live[i]; var old = _initial[i]; double sum = 0; int before = 0;
            for (int j = 0; j < 15; j++) { sum += (k[j] + Mix * (old[j] - before) / 32768.0) / (total + Mix); before = old[j]; c[j] = (ushort)Math.Min(32768, (int)Math.Round(sum * 32768)); }
            c[15] = (ushort)confidence;
        }
        for (int i = 0; i < _bitCount; i++)
        {
            double zero = _bitCounts[i * 2], one = _bitCounts[i * 2 + 1];
            if (zero + one > 0) _bits[i] = new BitModel { P0 = (ushort)Math.Clamp((zero + 1) / (zero + one + 2) * 65536, 64, 65472), N = (ushort)confidence };
        }
        _counts = _bitCounts = []; Snapshot();
        foreach (var c in _children) c.AdoptCounts(confidence);
    }

    /// <summary>事前学習の結果。初期の分布と違う表だけを入れる。</summary>
    internal void SavePrior(BinaryWriter w)
    {
        w.Write7BitEncodedInt(_count); w.Write7BitEncodedInt(_bitCount);
        int changed = 0; for (int i = 0; i < _count; i++) if (IsTrained(i)) changed++;
        w.Write7BitEncodedInt(changed); int last = 0;
        for (int i = 0; i < _count; i++)
        {
            if (!IsTrained(i)) continue; var c = _prior[i];
            w.Write7BitEncodedInt(i - last); last = i; w.Write((byte)c[15]);
            int used = 15; while (used > 0 && c[used - 1] == 32768) used--;      // 残りは 32768 と決まっているので省く
            w.Write((byte)used); for (int j = 0; j < used; j++) w.Write(c[j]);
        }
        for (int i = 0; i < _bitCount; i++) { w.Write(_bitsPrior[i].P0); w.Write((byte)_bitsPrior[i].N); }
        foreach (var t in _texts) t.Save(w);
        foreach (var c in _children) c.SavePrior(w);
    }
    private bool IsTrained(int i) => !MemoryMarshal.AsBytes(_prior.AsSpan(i, 1)).SequenceEqual(MemoryMarshal.AsBytes(_initial.AsSpan(i, 1)));

    /// <summary>事前学習を読み込む。失敗したら、呼ぶ前の状態のまま例外にする。</summary>
    public void LoadPrior(ReadOnlySpan<byte> bytes) { if (!_ready) Prepare(); Apply(bytes); Reset(); }
    private void Apply(ReadOnlySpan<byte> bytes)
    {
        var commit = new List<Action>();                                  // 全部を確かめてから、一度に反映する
        using var r = new BinaryReader(new MemoryStream(bytes.ToArray()), new UTF8Encoding(false, true));
        try { Parse(r, commit); if (r.BaseStream.Position != bytes.Length) throw new InvalidDataException(); }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException or FormatException or ArgumentException) { throw new InvalidDataException("事前学習のデータが、このモデルの形と合いません。", e); }
        foreach (var f in commit) f();
    }
    private void Parse(BinaryReader r, List<Action> commit)
    {
        if (r.Read7BitEncodedInt() != _count || r.Read7BitEncodedInt() != _bitCount) throw new InvalidDataException();
        var tables = _initial.AsSpan().ToArray(); var bits = new BitModel[_bitCount]; long i = 0;
        for (int n = r.Read7BitEncodedInt(); n > 0; n--)
        {
            i += (uint)r.Read7BitEncodedInt(); if (i >= _count) throw new InvalidDataException();
            Cdf16 c = default; int learned = r.ReadByte(), used = r.ReadByte(), before = 0; if (learned > Tables.MaxN || used > 15) throw new InvalidDataException();
            c[15] = (ushort)learned;
            for (int j = 0; j < 15; j++) { int v = j < used ? r.ReadUInt16() : 32768; if (v < before || v > 32768) throw new InvalidDataException(); c[j] = (ushort)v; before = v; }
            tables[i] = c;
        }
        for (i = 0; i < _bitCount; i++) { ushort p = r.ReadUInt16(); int n = r.ReadByte(); if (p == 0 || n > Tables.MaxN) throw new InvalidDataException(); bits[i] = new BitModel { P0 = p, N = (ushort)n }; }
        commit.Add(() => { _live = tables; _bits = bits; Snapshot(); });
        foreach (var t in _texts) { var words = TextModel.Load(r); commit.Add(() => t.SetWords(words)); }
        foreach (var c in _children) c.Parse(r, commit);
    }
    /// 見本から出発点を作り、作ったファイルを自分で読み込んだ状態で終わる。
    internal byte[] Train(Action run, int minimum, int confidence)
    {
        if (!_ready) Prepare();
        ToInitial();
        Count(run); AdoptWords(minimum);                                  // 1 回目: よく出る文字列を選ぶ
        Count(run); AdoptCounts(confidence);                              // 2 回目: 決まった文字列表のもとで数える
        var s = new MemoryStream(); SavePrior(new BinaryWriter(s)); var bytes = s.ToArray();
        LoadPrior(bytes);
        return bytes;
    }
}

/// <summary>符号化と復号を 1 つの Code で書く。復号時の value は中身が空の見本で、読んだ値を文脈に使ってはいけない。</summary>
public abstract class ContextModel<T> : ContextModel
{
    private Dictionary<byte, ContextModel<T>>? _older;
    public abstract T Code<TCoder>(ref TCoder c, T value) where TCoder : struct, IContextCoder, allows ref struct;
    /// <summary>古い計画番号のデータを読むモデル。読めない番号なら null。</summary>
    public virtual ContextModel<T>? ForPlan(byte plan) => null;
    /// <summary>書かれていた計画番号に合うモデルを選び、出発点へ戻して返す。</summary>
    internal ContextModel<T> Select(byte plan)
    {
        if (plan > 252) throw new InvalidDataException($"計画番号 {plan} は使われていません。データが壊れています。");
        ContextModel<T>? m = this;
        if (plan != Plan && (_older is null || !_older.TryGetValue(plan, out m)))
        {
            m = ForPlan(plan) ?? throw new InvalidDataException($"計画 {plan} のデータを読むモデルがありません(このモデルは計画 {Plan})。");
            if (m.Plan != plan) throw new InvalidOperationException($"ForPlan({plan}) が、計画 {m.Plan} のモデルを返しました。");
            (_older ??= [])[plan] = m;
        }
        m.Reset();
        return m;
    }
    internal override long WorkBytes { get { long n = base.WorkBytes; if (_older is not null) foreach (var m in _older.Values) n += m.WorkBytes; return n; } }
}

public abstract class KeptBase { internal abstract void Reset(); internal virtual long WorkBytes => 0; }
/// <summary>次のレコードへ持ち越す値。</summary>
public sealed class Kept<T> : KeptBase { private readonly T _initial; public T Value; internal Kept(T initial) => Value = _initial = initial; internal override void Reset() => Value = _initial; }
/// <summary>鍵ごとの前回値。</summary>
public sealed class KeptMap<TKey, TValue>(int capacity) : KeptBase where TKey : notnull
{
    private readonly Dictionary<TKey, TValue> _map = new(typeof(TKey).IsPrimitive || typeof(TKey).IsEnum ? new Seeded() : null);
    /// 相手が鍵を選べても、同じハッシュ値の鍵を並べられないようにする。結果のバイト列には影響しない。
    private sealed class Seeded : IEqualityComparer<TKey>
    {
        private static readonly ulong s_a = (ulong)Random.Shared.NextInt64(long.MinValue, long.MaxValue), s_b = (ulong)Random.Shared.NextInt64(long.MinValue, long.MaxValue) | 1;
        public bool Equals(TKey? x, TKey? y) => EqualityComparer<TKey>.Default.Equals(x, y);
        public int GetHashCode(TKey key)
        {
            ulong v = 0; Unsafe.WriteUnaligned(ref Unsafe.As<ulong, byte>(ref v), key);
            ulong high = Math.BigMul(v ^ s_a, s_b, out ulong low); return (int)((high ^ low) >> 32 ^ high ^ low);
        }
    }
    public bool TryGet(TKey key, out TValue value) => _map.TryGetValue(key, out value!);
    public void Set(TKey key, TValue value) { ref var slot = ref CollectionsMarshal.GetValueRefOrAddDefault(_map, key, out bool exists); slot = value; if (!exists && _map.Count > capacity) { _map.Clear(); _map[key] = value; } }
    internal override void Reset() => _map.Clear();
    internal override long WorkBytes => _map.Capacity * 32L;
}

public readonly struct SymbolModel(ContextModel owner, int symbols, int contexts, int hi, int lo)
{
    private static void ThrowSymbol(int v) => throw new InvalidDataException($"種類の番号 {v} が範囲外です。");
    internal static void ThrowContext(int context, int contexts) => throw new InvalidDataException($"文脈番号 {context} が範囲外です({contexts} 未満にしてください)。");
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Code<TC>(ref TC c, int value, int context = 0) where TC : struct, IContextCoder, allows ref struct
    {
        if ((uint)context >= (uint)contexts) ThrowContext(context, contexts);
        if (!TC.IsDecoding && (uint)value >= (uint)symbols) ThrowSymbol(value);
        int s = c.Symbol(lo < 0 ? value : value >> 4, ref owner.At(hi + context));
        if (lo >= 0) s = s << 4 | c.Symbol(value & 15, ref owner.At(lo + context * 16 + s));
        // 使わない番号にも最小の幅があるので、壊れた入力では範囲外の番号が出得る。文脈に使う前に止める。
        if (TC.IsDecoding && (uint)s >= (uint)symbols) ThrowSymbol(s);
        return s;
    }
}

public readonly struct FlagModel(ContextModel owner, int contexts, int at)
{
    internal void Set(int context, ushort p0, ushort n) => owner.BitAt(at + context) = new BitModel { P0 = p0, N = n };
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Code<TC>(ref TC c, bool value, int context = 0) where TC : struct, IContextCoder, allows ref struct
    {
        if ((uint)context >= (uint)contexts) SymbolModel.ThrowContext(context, contexts);
        return c.Bit(value ? 1 : 0, ref owner.BitAt(at + context)) != 0;
    }
}

/// <summary>整数。「けた数」を文脈つきで、上位 4 ビットをけた数ごとに適応で、残りをそのまま書く。</summary>
public readonly struct IntModel(ContextModel owner, int contexts, int length, int top)
{
    public ulong Code<TC>(ref TC c, ulong value, int context = 0) where TC : struct, IContextCoder, allows ref struct
    {
        if ((uint)context >= (uint)contexts) SymbolModel.ThrowContext(context, contexts);
        int bits = 64 - BitOperations.LeadingZeroCount(value), len = 0, step = 0, s;
        do
        {
            s = c.Symbol(Math.Min(bits - len, 15), ref owner.At(length + context * 5 + step));
            len += s; step++;
        } while (s == 15 && step < 5);
        if (len <= 1) return (ulong)len;
        if (len > 64) throw new InvalidDataException("整数のけた数が範囲外です。");
        int rest = len - 1, head = Math.Min(rest, 4);
        rest -= head;
        int lead = c.Symbol((int)(value >> rest) & ((1 << head) - 1), ref owner.At(top + len));
        if (TC.IsDecoding && lead >> head != 0) throw new InvalidDataException("整数の上位のけたが範囲外です。");
        ulong v = 1ul << head | (uint)lead;
        while (rest > 0)
        {
            int n = Math.Min(rest, 16);
            rest -= n;
            v = v << n | c.Raw((uint)(value >> rest) & ((1u << n) - 1), n);
        }
        return v;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public long CodeSigned<TC>(ref TC c, long value, int context = 0) where TC : struct, IContextCoder, allows ref struct
    {
        ulong z = Code(ref c, (ulong)(value << 1 ^ value >> 63), context);
        return (long)(z >> 1) ^ -(long)(z & 1);
    }
}

/// <summary>文字列。種別(既出・UTF-8・UTF-16・null)を先に書く。文字は UTF-8 の 1 バイトごとに、直前の 1 バイトを文脈にして書く。</summary>
public sealed class TextModel
{
    private const int Known = 0, Utf8Text = 1, Utf16Text = 2, Null = 3, MaxWords = 65536, MaxWordChars = 4 << 20, MaxPast = 1 << 20;
    private readonly ContextModel _owner; private readonly SymbolModel _kind; private readonly IntModel _id, _length; private readonly int _hi, _lo; private readonly FlagModel _hit; private readonly bool _repeats;
    private readonly Dictionary<string, int> _ids = []; private readonly List<string> _words = []; private int _frozen; private long _chars;
    private byte[] _buffer = new byte[64]; private char[] _text = new char[64];
    private byte[] _past = []; private int[] _last = []; private int _pastCount = 1, _epoch;       // 繰返し予想
    internal readonly Dictionary<string, int> Uses = [];

    internal TextModel(ContextModel owner, SymbolModel kind, IntModel id, IntModel length, int hi, int lo, FlagModel hit, bool repeats)
    {
        _owner = owner; _kind = kind; _id = id; _length = length; _hi = hi; _lo = lo; _hit = hit; _repeats = repeats;
        if (repeats) { _past = new byte[1024]; _last = new int[1 << 16]; }
    }

    public string Code<TC>(ref TC c, string value, int context = 0) where TC : struct, IContextCoder, allows ref struct
        => CodeOrNull(ref c, TC.IsDecoding ? null : value ?? throw new ArgumentNullException(nameof(value), "null があり得る項目では CodeOrNull を使ってください。"), context) ?? throw new InvalidDataException("null にならない文字列が null です。");

    public string? CodeOrNull<TC>(ref TC c, string? value, int context = 0) where TC : struct, IContextCoder, allows ref struct
    {
        int kind = 0, at = 0, n = 0;
        if (!TC.IsDecoding)
        {
            if (value is null) kind = Null;
            else if (_ids.TryGetValue(value, out at)) kind = Known;
            else
            {
                if (_buffer.Length < value.Length * 3) _buffer = new byte[value.Length * 3];
                kind = Utf8.FromUtf16(value, _buffer, out _, out n, replaceInvalidSequences: false) == OperationStatus.Done ? Utf8Text : Utf16Text;
                if (kind == Utf16Text) { n = value.Length * 2; MemoryMarshal.AsBytes(value.AsSpan()).CopyTo(_buffer); }     // 対になっていないサロゲートを含む
            }
            if (value is not null && _owner.Trace is not null) CollectionsMarshal.GetValueRefOrAddDefault(Uses, value, out _)++;
        }
        kind = _kind.Code(ref c, kind, context);
        if (kind == Null) return null;
        if (kind == Known)
        {
            ulong back = _id.Code(ref c, (ulong)(_words.Count - 1 - at), context);      // 0 = 最後に覚えた文字列
            if (back >= (ulong)_words.Count) throw new InvalidDataException("文字列の番号が範囲外です。");
            return _words[_words.Count - 1 - (int)back];
        }
        ulong length = _length.Code(ref c, (ulong)n);
        if (length > int.MaxValue / 4) throw new InvalidDataException("文字列が長すぎます。");
        c.ReserveBytes((long)length * 2 + 24);
        CodeBytes(ref c, n = (int)length);
        string s = TC.IsDecoding ? ToText(kind, n) : value!;
        if (_words.Count - _frozen >= MaxWords || _chars > MaxWordChars) { if (TC.IsDecoding && _ids.ContainsKey(s)) ThrowTwice(); Forget(); }
        if (!_ids.TryAdd(s, _words.Count)) ThrowTwice();                  // 登録済みの文字列は、必ず番号で書かれている
        _words.Add(s); _chars += s.Length;
        return s;
    }

    private static void ThrowTwice() => throw new InvalidDataException("登録済みの文字列が、もう一度書かれています。");

    private void CodeBytes<TC>(ref TC c, int n) where TC : struct, IContextCoder, allows ref struct
    {
        int prev = 0;
        if (!_repeats)
        {
            for (int i = 0; i < n; i++)
            {
                if (TC.IsDecoding && i == _buffer.Length) Array.Resize(ref _buffer, i * 2);      // 宣言された長さを信用して一度に確保しない
                _buffer[i] = (byte)(prev = OneByte(ref c, _buffer[i], prev));
            }
            return;
        }
        if (_pastCount > MaxPast) ForgetPast();
        int ptr = 0, run = 0; uint h = 0;
        for (int i = 0; i < n; i++)
        {
            if (TC.IsDecoding && i == _buffer.Length) Array.Resize(ref _buffer, i * 2);
            if (_pastCount == _past.Length) Array.Resize(ref _past, _past.Length * 2);
            // 直前 4 バイトが前に出た場所の「次の 1 バイト」を予想し、当たり外れを先に書く。
            uint slot = h * 2654435761u >> 16;
            if (ptr == 0) { ptr = Math.Max(0, _last[slot] - _epoch); run = 0; }
            _last[slot] = _epoch + _pastCount;
            int b = _buffer[i];
            if (ptr != 0)
            {
                byte guess = _past[ptr];
                if (_hit.Code(ref c, b == guess, Math.Min(run, 31))) { b = guess; ptr++; run++; }
                else { ptr = 0; run = 0; b = OneByte(ref c, b, prev); }
            }
            else b = OneByte(ref c, b, prev);
            _buffer[i] = _past[_pastCount++] = (byte)b; prev = b; h = h << 8 | (uint)b;
        }
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int OneByte<TC>(ref TC c, int b, int prev) where TC : struct, IContextCoder, allows ref struct
    {
        int hi = c.Symbol(b >> 4, ref _owner.At(_hi + prev));
        return hi << 4 | c.Symbol(b & 15, ref _owner.At(_lo + prev * 16 + hi));
    }
    private string ToText(int kind, int n)
    {
        if (kind == Utf16Text) return (n & 1) == 0 ? new string(MemoryMarshal.Cast<byte, char>(_buffer.AsSpan(0, n))) : throw new InvalidDataException("文字列の長さが合いません。");
        if (_text.Length < n) _text = new char[Math.Max(n, _text.Length * 2)];
        return Utf8.ToUtf16(_buffer.AsSpan(0, n), _text, out _, out int chars, replaceInvalidSequences: false) == OperationStatus.Done ? new string(_text, 0, chars) : throw new InvalidDataException("文字列が UTF-8 として正しくありません。");
    }

    internal long WorkBytes => _buffer.Length + _text.Length * 2L + _past.Length + _words.Capacity * 8L + _ids.Capacity * 32L;
    internal void Reset() { Forget(); if (_repeats) ForgetPast(); }
    private void Forget() { for (int i = _words.Count - 1; i >= _frozen; i--) _ids.Remove(_words[i]); _words.RemoveRange(_frozen, _words.Count - _frozen); _chars = 0; }
    /// 位置の基準をずらすだけで、前の履歴をすべて無効にする。
    private void ForgetPast() { _epoch += _pastCount; _pastCount = 1; if (_epoch > 1 << 30) { Array.Clear(_last); _epoch = 0; } }

    internal void Adopt(int minimum) { Forget(); SetWords(Uses.Where(x => x.Value >= minimum && IsValidText(x.Key)).OrderBy(x => x.Value).ThenBy(x => x.Key, StringComparer.Ordinal).TakeLast(4096).Select(x => x.Key)); }
    /// 対になっていないサロゲートを含む文字列は、ファイルの UTF-8 に直せない。
    private static bool IsValidText(string s) { try { new UTF8Encoding(false, true).GetByteCount(s); return true; } catch (EncoderFallbackException) { return false; } }
    internal void SetWords(IEnumerable<string> words) { _ids.Clear(); _words.Clear(); foreach (var w in words) { _ids[w] = _words.Count; _words.Add(w); } _frozen = _words.Count; _chars = 0; }
    internal void Save(BinaryWriter w) { w.Write7BitEncodedInt(_frozen); for (int i = 0; i < _frozen; i++) w.Write(_words[i]); }
    internal static List<string> Load(BinaryReader r) { var a = new List<string>(); var seen = new HashSet<string>(); for (int n = r.Read7BitEncodedInt(); n > 0; n--) { string s = r.ReadString(); if (!seen.Add(s)) throw new InvalidDataException(); a.Add(s); } return a; }
    internal void AddTo(IncrementalHash h) { for (int i = 0; i < _frozen; i++) { h.AppendData(Encoding.Unicode.GetBytes(_words[i])); h.AppendData([0, 0]); } }
}

/// <summary>一覧。件数のあとに要素を並べる。前の要素の情報は要素モデルが持つ。</summary>
public class ListContext<T> : ContextModel<List<T>>
{
    private readonly IntModel _count; private readonly ContextModel<T> _item;
    public ListContext(ContextModel<T> item) { _count = Integer(); _item = Child(item); }
    public override byte Plan => _item.Plan;
    public override ContextLimits Limits => _item.Limits;
    public override ContextModel<List<T>>? ForPlan(byte plan) => _item.ForPlan(plan) is { } old ? new ListContext<T>(old) : null;
    public override List<T> Code<TC>(ref TC c, List<T> value)
    {
        ulong n = _count.Code(ref c, TC.IsDecoding ? 0ul : (ulong)value.Count);
        if (!TC.IsDecoding)
        {
            foreach (var v in CollectionsMarshal.AsSpan(value)) _item.Code(ref c, v is null ? throw new InvalidDataException("一覧の要素に null があります。") : v);
            return value;
        }
        c.Reserve((long)Math.Min(n, long.MaxValue), Unsafe.SizeOf<T>() + ContextCoder.ObjectBytes<T>());
        var list = new List<T>((int)Math.Min(n, 1024));       // 宣言された件数を信用して一度に確保しない
        for (ulong i = 0; i < n; i++) list.Add(_item.Code(ref c, ContextCoder.Blank<T>()));
        return list;
    }
}
public class ListContext<T, TItem>() : ListContext<T>(new TItem()) where TItem : ContextModel<T>, new();

public static class ContextCoder
{
    private static class BlankOf<T>
    {
        public static readonly T Value; public static readonly int Bytes;
        static BlankOf()
        {
            var t = typeof(T);
            if (t.IsArray) Value = (T)(object)Array.CreateInstanceFromArrayType(t, 0);
            else if (t == typeof(string)) Value = (T)(object)"";
            else if (t.IsValueType || t.IsAbstract || t.IsInterface) Value = default!;
            else { Value = (T)RuntimeHelpers.GetUninitializedObject(t); long before = GC.GetAllocatedBytesForCurrentThread(); GC.KeepAlive(RuntimeHelpers.GetUninitializedObject(t)); Bytes = (int)(GC.GetAllocatedBytesForCurrentThread() - before); }   // 1 回目は準備の分も確保するので、2 回目を測る
        }
    }
    /// <summary>復号時に Code へ渡す空の見本。結果には使われない。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)] public static T Blank<T>() => BlankOf<T>.Value;
    /// <summary>T の 1 個が使うメモリの大きさ(参照の先は含まない)。値型は 0。</summary>
    public static int ObjectBytes<T>() => BlankOf<T>.Bytes;

    /// <summary>1 個を独立した塊として書く。長さは付けない(復号側が終わりを計算できる)。</summary>
    public static void Encode<T, TWriter>(ref TWriter output, T value, ContextModel<T> model) where TWriter : IBufferWriter<byte>
    {
        model.Reset();
        var e = new RangeEncoder<BufferSink<TWriter>>(new(ref output), model.Limits);
        model.Code(ref e, value);
        e.Finish();
    }
    public static byte[] Encode<T>(T value, ContextModel<T> model)
    {
        var w = t_buffer ??= new ArrayBufferWriter<byte>(4096); w.ResetWrittenCount();
        Encode(ref w, value, model);
        return w.WrittenSpan.ToArray();
    }
    [ThreadStatic] private static ArrayBufferWriter<byte>? t_buffer;

    public static T Decode<T>(ReadOnlySpan<byte> input, ContextModel<T> model, out int consumed)
    {
        model.Reset();
        var d = new RangeDecoder(input, model.Limits);
        T v = model.Code(ref d, Blank<T>());
        consumed = (int)d.Finish();
        return v;
    }
    public static T Decode<T>(ReadOnlySpan<byte> input, ContextModel<T> model) => Decode(input, model, out _);

    /// <summary>書いたときの大きさをビットで測る。</summary>
    public static double Measure<T>(T value, ContextModel<T> model) { model.Reset(); var c = new CostCoder(); model.Code(ref c, value); return c.Bits; }

    /// <summary>見本から出発点を作る。messages は、本番の 1 通と同じ単位に分けて渡す。戻り値を Prior で返すと、組込みでも使われる。</summary>
    public static byte[] Train<T>(IReadOnlyCollection<T> messages, ContextModel<T> model, int confidence = 3, int minimumWordCount = 5)
    {
        void Run() { var c = new CountingCoder(); foreach (var m in messages) { model.Reset(); model.Code(ref c, m); } }
        return model.Train(Run, minimumWordCount, Math.Clamp(confidence, 0, Tables.MaxN));
    }

    /// <summary>試験用。手書きのモデルの間違いを探す。数十件以上の、既定値でない値を含むデータで呼ぶ。</summary>
    public static void Verify<T>(T value, ContextModel<T> model, Func<T, T, bool> same)
    {
        try
        {
            model.Trace = []; var bytes = Encode(value, model); var written = model.Trace;
            model.Trace = null;                                   // 2 回目は、1 回目の記録に足さない
            if (!Encode(value, model).AsSpan().SequenceEqual(bytes)) Fail("続けて 2 回書くと、結果が変わります。持ち越す値が初期値に戻っていません。Keep を使ってください。");
            model.Trace = []; T back = default!; string? error = null;
            try { back = Decode(bytes, model); }
            catch (InvalidDataException e) { error = e.Message; }
            catch (Exception e) when (e is NullReferenceException or ArgumentNullException) { Fail("復号のときに、v のメンバーの中へ触っています。先に TCoder.IsDecoding を見てください。"); }
            var read = model.Trace; int at = 0;
            while (at < written.Count && at < read.Count && written[at] == read[at]) at++;
            if (at != written.Count || at != read.Count) Fail($"符号化と復号で、{at + 1} 回目に使う表が違います。文脈は Code が返した値だけで決めてください。");
            if (error is not null) Fail($"読み戻せません: {error}");
            if (!Encode(back, model).AsSpan().SequenceEqual(bytes) || !same(value, back)) Fail("読み戻した値が元と違います。差の基準や覚える値に v を使っていないか、戻り値の組立てに漏れがないかを確かめてください。");
        }
        finally { model.Trace = null; }
        static void Fail(string m) => throw new InvalidOperationException(m);
    }
}
