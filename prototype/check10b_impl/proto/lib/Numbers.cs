using System.Numerics;
namespace ContextEncDec;
public enum NumberStyle { Runs, Frequent, Even, Ascending }

/// 0〜count-1 の番号。count は両側が知っている
public sealed class NumberModel : KeptBase
{
    readonly NumberStyle _style; readonly int _contexts, _learned; readonly SymbolModel _move; readonly FlagModel _tree; readonly IntModel _step; int _prev = -1, _last = 2;
    internal NumberModel(NumberStyle s, int contexts, int learned, SymbolModel move, FlagModel tree, IntModel step) { _style = s; _contexts = contexts; _learned = learned; _move = move; _tree = tree; _step = step; }
    internal override void Reset() { _prev = -1; _last = 2; }
    /// 見積り用。出た回数から、学び終えた状態を作る。戻り値は、各節を通る回数で決まる学習の費用(ビット)
    internal double Prime(int[] counts, double scale)
    {
        int count = counts.Length, bits = 32 - BitOperations.LeadingZeroCount((uint)(count - 1)), low = Math.Max(0, bits - _learned); double cost = 0; if (count < 2) return 0;
        var sum = new long[count + 1]; for (int i = 0; i < count; i++) sum[i + 1] = sum[i] + counts[i];
        long S(long a, long b) => sum[Math.Min(b, count)] - sum[Math.Min(a, count)];
        for (int at = bits - 1; at >= low; at--) for (long p = 0; (p * 2 + 1) << at < count; p++)
        {
            long a = (p * 2) << at, m = (p * 2 + 1) << at, b = (p * 2 + 2) << at; long zero = S(a, m), all = S(a, b); if (all == 0) continue;
            double q = (zero + 0.5) / (all + 1); _tree.Set((1 << (bits - 1 - at)) + (int)p, (ushort)Math.Clamp((int)(q * 65536), 64, 65472), 31); cost += Learn(all * scale);
        }
        return cost;
    }
    internal static double Learn(double visits) => visits <= 0 ? 0 : visits < 1 ? 0.27 * visits : Math.Min(2.6, 0.27 + 0.355 * Math.Log2(visits));
    static void Bad() => throw new InvalidDataException("番号が範囲外です。");
    public int Code<TC>(ref TC c, int v, int count, int context = 0) where TC : struct, IContextCoder, allows ref struct
    {
        if ((uint)context >= (uint)_contexts || count < 0 || !TC.IsDecoding && (uint)v >= (uint)count) throw new ArgumentOutOfRangeException(nameof(v));
        if (count == 0) Bad();
        if (count == 1) return _prev = 0;
        int x;
        switch (_style)
        {
            case NumberStyle.Even: x = (int)c.Uniform((uint)v, (uint)count); break;
            case NumberStyle.Frequent: x = Tree(ref c, v, count, context); break;
            case NumberStyle.Ascending:
                int from = Math.Max(_prev, 0); if (!TC.IsDecoding && v < from) throw new ArgumentOutOfRangeException(nameof(v), "番号が小さい順に並んでいません。");
                ulong step = _step.Code(ref c, (ulong)(v - from), context * 3 + _last); if (step >= (ulong)(count - from)) Bad();
                x = from + (int)step; _last = (int)Math.Min(step, 2); break;
            default:
                int move = _move.Code(ref c, v == _prev ? 0 : v == _prev + 1 ? 1 : 2, context * 3 + _last);
                if (move < 2) { x = _prev + move; if ((uint)x >= (uint)count) Bad(); } else { x = Tree(ref c, v, count, context); if (x == _prev || x == _prev + 1) Bad(); }
                _last = move; break;
        }
        return _prev = x;
    }
    int Tree<TC>(ref TC c, int v, int count, int context) where TC : struct, IContextCoder, allows ref struct
    {
        int bits = 32 - BitOperations.LeadingZeroCount((uint)(count - 1)), low = Math.Max(0, bits - _learned), p = 0;
        for (int at = bits - 1; at >= low; at--)
        {
            if ((long)(p * 2 + 1) << at >= count) { p <<= 1; continue; }
            p = p << 1 | (_tree.Code(ref c, (v >> at & 1) != 0, (context << _learned) + (1 << (bits - 1 - at)) + p) ? 1 : 0);
        }
        if (low == 0) return p;
        int from = p << low; return from + (int)c.Uniform((uint)(v - from), (uint)Math.Min(1L << low, count - from));
    }
}
public interface IKeyNumbers<TKey> { int Count { get; } TKey this[int number] { get; } int IndexOf(TKey key); }
public readonly record struct KeyRange(int First, int Count);
public sealed class KeyNumbers<TKey> : KeptBase, IKeyNumbers<TKey> where TKey : notnull
{
    readonly List<TKey> _keys = []; readonly Dictionary<TKey, int> _numbers; readonly int _capacity; bool _written; internal bool Fixed; internal long Version;
    internal KeyNumbers(int capacity, IEqualityComparer<TKey>? cmp) { _capacity = capacity; _numbers = new(cmp); }
    internal override void Reset() { _keys.Clear(); _numbers.Clear(); Fixed = _written = false; Version++; }
    public int Count => _keys.Count; public TKey this[int number] => _keys[number];
    public int IndexOf(TKey key) => _written || Count == 0 ? _numbers.GetValueOrDefault(key, -1) : throw new InvalidOperationException("読込みで作った番号表は、書込みに使えません。");
    public void Add<TC>(ref TC c, TKey key) where TC : struct, IContextCoder, allows ref struct
    {
        if (Fixed) throw new InvalidOperationException("番号を使い始めた後は、キーを足せません。");
        if (_keys.Count == _capacity) { if (TC.IsDecoding) throw new InvalidDataException("キーの件数が上限を超えます。"); throw new InvalidOperationException("キーの件数が上限を超えます。"); }
        _written = !TC.IsDecoding; if (_written && !_numbers.TryAdd(key, _keys.Count)) throw new InvalidOperationException("同じキーが 2 回あります。"); _keys.Add(key);
    }
}
public sealed class ReferenceModel<TKey> : KeptBase where TKey : notnull
{
    readonly IKeyNumbers<TKey> _keys; readonly IntModel _count; readonly FlagModel _some; readonly NumberModel _number; long _version = -1;
    internal ReferenceModel(IKeyNumbers<TKey> k, IntModel count, FlagModel some, NumberModel number) { _keys = k; _count = count; _some = some; _number = number; }
    internal override void Reset() => _version = -1;
    void Start<TC>(ref TC c) where TC : struct, IContextCoder, allows ref struct
    {
        var own = _keys as KeyNumbers<TKey>; long now = own?.Version ?? 0; if (_version == now) return; if (_version >= 0) throw new InvalidOperationException("番号表が途中で初期化されました。");
        if (own is not null) own.Fixed = true; _version = now; if (_count.Code(ref c, (ulong)_keys.Count) != (ulong)_keys.Count) throw new InvalidDataException("親の件数が、書いたときと違います。");
    }
    public TKey Code<TC>(ref TC c, TKey key, int context = 0) where TC : struct, IContextCoder, allows ref struct => Code(ref c, key, new KeyRange(0, _keys.Count), context);
    public TKey Code<TC>(ref TC c, TKey key, KeyRange r, int context = 0) where TC : struct, IContextCoder, allows ref struct
    {
        Start(ref c); if ((uint)r.First > (uint)_keys.Count || (uint)r.Count > (uint)(_keys.Count - r.First)) throw new ArgumentOutOfRangeException(nameof(r));
        int n = 0; if (!TC.IsDecoding && ((n = _keys.IndexOf(key)) < r.First || n - r.First >= r.Count)) throw new InvalidOperationException("親が、番号表か候補の中にありません: " + key);
        return _keys[r.First + _number.Code(ref c, n - r.First, r.Count, context)];
    }
    internal bool Some<TC>(ref TC c, bool some, int context) where TC : struct, IContextCoder, allows ref struct { Start(ref c); return _some.Code(ref c, some, context); }
    public TKey? CodeOrNull<TC>(ref TC c, TKey? key, int context = 0) where TC : struct, IContextCoder, allows ref struct => Some(ref c, key is not null, context) ? Code(ref c, key!, context) : default;
}
public static class KeyNumbersExtensions
{
    public static TKey? CodeOrNull<TC, TKey>(this ReferenceModel<TKey> m, ref TC c, TKey? key, int context = 0) where TC : struct, IContextCoder, allows ref struct where TKey : struct => m.Some(ref c, key is not null, context) ? m.Code(ref c, key.GetValueOrDefault(), context) : null;
    public static KeyRange FindRange<TKey>(this IKeyNumbers<TKey> keys, Func<TKey, int> compare)
    { int Bound(int limit) { int lo = 0, hi = keys.Count; while (lo < hi) { int mid = lo + (hi - lo) / 2; if (compare(keys[mid]) < limit) lo = mid + 1; else hi = mid; } return lo; } int first = Bound(0); return new(first, Bound(1) - first); }
}
