using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ContextEncDec;

/// <summary>1 つの型の「文脈の決め方」と「学習状態」。スレッドをまたいで同時に使わない。</summary>
public abstract class ContextModel
{
    private Cdf16[] _live = new Cdf16[64], _prior = [];
    private BitModel[] _bits = new BitModel[16], _bitsPrior = [];
    private int[] _touched = []; private int _touchedCount, _count, _bitCount;
    private readonly List<TextModel> _texts = new();
    private readonly List<ContextModel> _children = new();

    // ---- 値モデルの宣言(コンストラクターで呼ぶ) ----
    protected SymbolModel Symbols(int symbols, int contexts = 1)
    {
        if (symbols is < 1 or > 256) throw new ArgumentOutOfRangeException(nameof(symbols));
        bool small = symbols <= 16;
        return new SymbolModel(this, symbols, Allocate(contexts, small ? symbols : (symbols + 15) / 16), small ? -1 : Allocate(contexts * 16, 16));
    }
    protected FlagModel Flag(int contexts = 1)
    {
        int at = _bitCount; _bitCount += contexts;
        if (_bits.Length < _bitCount) Array.Resize(ref _bits, Math.Max(_bitCount, _bits.Length * 2));
        _bits.AsSpan(at, contexts).Fill(BitModel.Uniform);
        return new FlagModel(this, at);
    }
    protected IntModel Integer(int contexts = 1) => new(this, Allocate(contexts * 5, 16), Allocate(65, 16));
    protected TextModel Text(int contexts = 1, bool match = false) { int hit = 0; if (match) { Flag(32); hit = _bitCount - 32; } var t = new TextModel(Allocate(256, 16), Allocate(4096, 16), Integer(), Integer(contexts), this) { Match = match, _hit = hit }; _texts.Add(t); return t; }
    protected T Child<T>(T model) where T : ContextModel { _children.Add(model); return model; }

    private int Allocate(int n, int symbols)
    {
        int at = _count; _count += n;
        if (_live.Length < _count) Array.Resize(ref _live, Math.Max(_count, _live.Length * 2));
        _live.AsSpan(at, n).Fill(Cdf16.Uniform(symbols));
        return at;
    }

    /// <summary>検査用。使った文脈番号の並びを記録する(通常は null で、比較 1 回だけの費用)。</summary>
    internal List<int>? Trace { get => _trace; set { _trace = value; foreach (var c in _children) c.Trace = value; } }
    private List<int>? _trace;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ref Cdf16 At(int i)
    {
        _trace?.Add(i); if (Counting) { LastOwner = this; LastIndex = i; }
        int n = _touchedCount; var log = _touched;
        if ((uint)n < (uint)log.Length) { log[n] = i; _touchedCount = n + 1; }
        return ref _live[i];
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ref BitModel BitAt(int i) { _trace?.Add(~i); if (Counting) { LastOwner = this; LastIndex = i; } return ref _bits[i]; }
    internal static bool Counting; internal static ContextModel? LastOwner; internal static int LastIndex;
    private int[]? _counts, _bitCounts;
    internal void Count(int s) { (_counts ??= new int[_count * 16])[LastIndex * 16 + s]++; }
    internal void CountBit(int b) { (_bitCounts ??= new int[_bitCount * 2])[LastIndex * 2 + b]++; }
    internal void NextMessage() { foreach (var c in _children) c.NextMessage(); OnReset(); }
    /// 件数表から出発点を作る。n0 = 学習回数の出発値。uniform 分布を重み a で混ぜる
    internal void FreezeFromCounts(int n0, double a = 2)
    {
        for (int i = 0; i < _count && _counts is not null; i++)
        {
            var k = _counts.AsSpan(i * 16, 16); long total = 0; foreach (int x in k) total += x; if (total == 0) continue;
            ref var c = ref _live[i]; double acc = 0; int before = 0; var u = c;
            for (int j = 0; j < 15; j++) { int up = u[j]; acc += (k[j] + a * (up - before) / 32768.0) / (total + a); before = up; c[j] = (ushort)Math.Min(32768, (int)Math.Round(acc * 32768)); }
            c[15] = (ushort)n0;
        }
        for (int i = 0; i < _bitCount && _bitCounts is not null; i++) { double z = _bitCounts[i * 2], o = _bitCounts[i * 2 + 1]; if (z + o == 0) continue; _bits[i].P0 = (ushort)Math.Clamp((z + 1) / (z + o + 2) * 65536, 64, 65472); _bits[i].N = (ushort)n0; }
        Snapshot(); foreach (var c in _children) c.FreezeFromCounts(n0, a);
    }
    internal void Snapshot() { _prior = _live.AsSpan(0, _count).ToArray(); _bitsPrior = _bits.AsSpan(0, _bitCount).ToArray(); _touched = new int[Math.Max(64, _count / 4)]; _touchedCount = 0; foreach (var t in _texts) t.Freeze(); OnReset(); }

    public int StateBytes => _count * 32 + _bitCount * 4 + _children.Sum(c => c.StateBytes);

    /// <summary>いまの学習結果を、これ以降の Reset で戻る出発点にする。</summary>
    public static int Cap = 14;
    public void Freeze()
    {
        _prior = _live.AsSpan(0, _count).ToArray(); _bitsPrior = _bits.AsSpan(0, _bitCount).ToArray();
        // 学習済みでも適応が止まらないよう、学習回数に上限をかける。
        foreach (ref var c in _prior.AsSpan()) if (c[15] > Cap) c[15] = (ushort)Cap;
        foreach (ref var b in _bitsPrior.AsSpan()) if (b.N > Cap) b.N = (ushort)Cap;
        _prior.CopyTo(_live, 0); _bitsPrior.CopyTo(_bits, 0);
        _touched = new int[Math.Max(64, _count / 4)]; _touchedCount = 0;
        foreach (var t in _texts) t.Freeze();
        foreach (var c in _children) c.Freeze();
        OnReset();
    }

    /// <summary>出発点へ戻す。前回触った分布だけを戻すので、費用は大きさではなく使った量に比例する。</summary>
    public void Reset()
    {
        if (_prior.Length != _count) Freeze();
        else
        {
            if (_touchedCount < _touched.Length) foreach (int i in _touched.AsSpan(0, _touchedCount)) _live[i] = _prior[i];
            else _prior.CopyTo(_live, 0);
            _touchedCount = 0; _bitsPrior.CopyTo(_bits, 0);
            foreach (var t in _texts) t.Reset();
            foreach (var c in _children) c.Reset();
            OnReset();
        }
    }

    /// <summary>直前値など、自分で持つ文脈を初期値に戻す。</summary>
    protected virtual void OnReset() { }
}

/// <summary>符号化と復号を 1 つの Code で書く。復号時の value は中身が空の見本で、読んだ値を文脈に使ってはいけない。</summary>
public abstract class ContextModel<T> : ContextModel
{
    public abstract T Code<TCoder>(ref TCoder c, T value) where TCoder : struct, IContextCoder, allows ref struct;
}

public readonly struct SymbolModel(ContextModel owner, int symbols, int hi, int lo)
{
    private static void ThrowOutOfRange(int v) => throw new InvalidDataException($"種類の番号 {v} が範囲外です。");
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Code<TC>(ref TC c, int value, int context = 0) where TC : struct, IContextCoder, allows ref struct
    {
        if (!TC.IsDecoding && (uint)value >= (uint)symbols) ThrowOutOfRange(value);
        int s = c.Symbol(lo < 0 ? value : value >> 4, ref owner.At(hi + context));
        if (lo >= 0) s = s << 4 | c.Symbol(value & 15, ref owner.At(lo + context * 16 + s));
        // 使わない番号にも最小の幅があるので、壊れた入力では範囲外の番号が出得る。文脈に使う前に止める。
        if (TC.IsDecoding && (uint)s >= (uint)symbols) ThrowOutOfRange(s);
        return s;
    }
}

public readonly struct FlagModel(ContextModel owner, int at)
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Code<TC>(ref TC c, bool value, int context = 0) where TC : struct, IContextCoder, allows ref struct
        => c.Bit(value ? 1 : 0, ref owner.BitAt(at + context)) != 0;
}

/// <summary>整数。「けた数」を文脈つきで、上位 4 ビットをけた数ごとに適応で、残りをそのまま書く。</summary>
public readonly struct IntModel(ContextModel owner, int length, int top)
{
    public ulong Code<TC>(ref TC c, ulong value, int context = 0) where TC : struct, IContextCoder, allows ref struct
    {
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
        ulong v = 1ul << head | (uint)c.Symbol((int)(value >> rest) & ((1 << head) - 1), ref owner.At(top + len));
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

/// <summary>文字列(試作は U+00FF まで)。直前の 1 文字を文脈にする。前に出た文字列は番号だけを書く。</summary>
public sealed class TextModel
{
    private readonly int _hi, _lo; private readonly IntModel _length, _id; private readonly ContextModel _owner;
    private readonly Dictionary<string, int> _ids = new(); private readonly List<string> _words = new();
    private char[] _buffer = new char[64]; private int _frozen;
    public int MaxLength { get; init; } = 1 << 20;
    internal bool Match; internal int _hit; private char[] _past = new char[1024]; private int _pastCount = 1; private readonly int[] _last = new int[1 << 16];
    internal TextModel(int hi, int lo, IntModel length, IntModel id, ContextModel owner) { _hi = hi; _lo = lo; _length = length; _id = id; _owner = owner; }
    internal void Freeze() => _frozen = _words.Count;
    internal void Reset() { if (Match) { _pastCount = 1; Array.Clear(_last); } for (int i = _words.Count - 1; i >= _frozen; i--) _ids.Remove(_words[i]); if (_words.Count > _frozen) _words.RemoveRange(_frozen, _words.Count - _frozen); }

    public string Code<TC>(ref TC c, string value, int context = 0) where TC : struct, IContextCoder, allows ref struct
    {
        int id = TC.IsDecoding ? 0 : _ids.TryGetValue(value, out int found) ? _words.Count - found : 0;
        ulong got = _id.Code(ref c, (ulong)id, context);              // 0 = 初めて出た文字列
        if (got > (ulong)_words.Count) throw new InvalidDataException("文字列番号が範囲外です。");
        if (got != 0) return _words[_words.Count - (int)got];
        ulong length = _length.Code(ref c, TC.IsDecoding ? 0ul : (ulong)value.Length);
        if (length > (ulong)MaxLength) throw new InvalidDataException("文字列が長すぎます。");
        int n = (int)length, prev = 0;
        if (_buffer.Length < n) _buffer = new char[n];
        int ptr = 0, run = 0; uint h = 0;
        if (Match) { if (_past.Length < _pastCount + n + 1) Array.Resize(ref _past, Math.Max(_past.Length * 2, _pastCount + n + 1)); }
        for (int i = 0; i < n; i++)
        {
            int ch = TC.IsDecoding ? 0 : value[i];
            if (Match)
            {
                // 直前 4 文字が前に出た場所の「次の 1 文字」を予想し、当たり外れを先に書く。
                uint slot = (h * 2654435761u) >> 16;
                if (ptr == 0) { ptr = _last[slot]; run = 0; }
                _last[slot] = _pastCount;
                if (ptr != 0)
                {
                    char guess = _past[ptr];
                    if (c.Bit(ch == guess ? 1 : 0, ref _owner.BitAt(_hit + Math.Min(run, 31))) != 0)
                    { _buffer[i] = guess; prev = guess & 255; _past[_pastCount++] = guess; h = h << 8 | (uint)prev; ptr++; run++; continue; }
                    ptr = 0; run = 0;
                }
            }
            int hi = c.Symbol(ch >> 4 & 15, ref _owner.At(_hi + prev));
            int b = hi << 4 | c.Symbol(ch & 15, ref _owner.At(_lo + prev * 16 + hi));
            _buffer[i] = (char)b; prev = b;
            if (Match) { _past[_pastCount++] = (char)b; h = h << 8 | (uint)b; }
        }
        string s = TC.IsDecoding ? new string(_buffer, 0, n) : value;
        _ids[s] = _words.Count; _words.Add(s);
        return s;
    }
}

/// <summary>一覧。件数のあとに要素を並べる。前の要素の情報は要素モデルが持つ。</summary>
public sealed class ListContext<T, TItem> : ContextModel<List<T>> where TItem : ContextModel<T>, new()
{
    private readonly IntModel _count; private readonly TItem _item;
    public int MaxCount { get; init; } = 1 << 24;
    public ListContext() { _count = Integer(); _item = Child(new TItem()); }
    public override List<T> Code<TC>(ref TC c, List<T> value)
    {
        ulong n = _count.Code(ref c, TC.IsDecoding ? 0ul : (ulong)value.Count);
        if (n > (ulong)MaxCount) throw new InvalidDataException("件数が多すぎます。");
        if (!TC.IsDecoding) { foreach (var v in CollectionsMarshal.AsSpan(value)) _item.Code(ref c, v); return value; }
        var list = new List<T>((int)Math.Min(n, 1024));       // 宣言された件数を信用して一度に確保しない
        for (ulong i = 0; i < n; i++) list.Add(_item.Code(ref c, ContextCoder.Blank<T>()));
        return list;
    }
}

public static class ContextCoder
{
    private static class BlankOf<T> { public static readonly T Value = typeof(T).IsValueType || typeof(T) == typeof(string) || typeof(T).IsAbstract ? default! : (T)RuntimeHelpers.GetUninitializedObject(typeof(T)); }
    /// <summary>復号時に Code へ渡す空の見本。結果には使われない。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)] public static T Blank<T>() => BlankOf<T>.Value;

    /// <summary>開発・試験用。符号化と復号で、使った文脈番号の並びまで同じかを確かめる。往復の一致だけでは文脈の書き間違いを見逃す。</summary>
    public static void Verify<T>(T value, ContextModel<T> model)
    {
        try
        {
            model.Trace = []; var bytes = Encode(value, model); var written = model.Trace;
            model.Trace = []; string? error = null;
            try { Decode(bytes, model); } catch (InvalidDataException e) { error = e.Message; }
            var read = model.Trace; int at = 0;
            while (at < written.Count && at < read.Count && written[at] == read[at]) at++;
            if (error is not null || at != written.Count || at != read.Count)
                throw new InvalidOperationException($"符号化と復号で {at + 1} 個目の文脈が違います。文脈は Code が返した値だけで決めてください。");
        }
        finally { model.Trace = null; }
    }

    /// <summary>1 個を独立した塊として書く。長さは付けない(復号側が終わりを計算できる)。</summary>
    public static void Encode<T, TB>(ref TB output, T value, ContextModel<T> model) where TB : IBufferWriter<byte>
    {
        model.Reset();
        var e = new RangeEncoder<BufferSink<TB>>(new(ref output));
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
        var d = new RangeDecoder(input);
        T v = model.Code(ref d, Blank<T>());
        consumed = (int)d.Finish();
        return v;
    }
    public static T Decode<T>(ReadOnlySpan<byte> input, ContextModel<T> model) => Decode(input, model, out _);
}

public struct CountingCoder : IContextCoder
{
    public static bool IsDecoding => false;
    public int Bit(int bit, ref BitModel m) { ContextModel.LastOwner!.CountBit(bit); return bit; }
    public int Symbol(int s, ref Cdf16 m) { ContextModel.LastOwner!.Count(s); return s; }
    public uint Raw(uint v, int bits) => v;
}
