using System.Numerics;
namespace ContextEncDec;
public enum NumberStyle { Runs, Frequent, Even, Ascending }

/// 0〜count-1 の番号。count は両側が知っている
public sealed class NumberModel : KeptBase
{
    readonly NumberStyle _style; readonly int _contexts, _learned; readonly SymbolModel _move; readonly FlagModel _tree; readonly IntModel _step; int _prev = -1, _last = 2;
    internal NumberModel(NumberStyle s, int contexts, int learned, SymbolModel move, FlagModel tree, IntModel step) { _style = s; _contexts = contexts; _learned = learned; _move = move; _tree = tree; _step = step; }
    internal override void Reset() { _prev = -1; _last = 2; }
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
public sealed class KeyNumbers<TKey> : KeptBase where TKey : notnull
{
    readonly List<TKey> _keys = []; readonly Dictionary<TKey, int> _numbers; readonly int _capacity; internal bool Fixed, Written; internal long Version;
    internal KeyNumbers(int capacity, IEqualityComparer<TKey>? cmp) { _capacity = capacity; _numbers = new(cmp); }
    internal override void Reset() { _keys.Clear(); _numbers.Clear(); Fixed = Written = false; Version++; }
    public int Count => _keys.Count; public TKey this[int number] => _keys[number];
    public void Add<TC>(ref TC c, TKey key) where TC : struct, IContextCoder, allows ref struct
    {
        if (Fixed) throw new InvalidOperationException("番号を使い始めた後は、キーを足せません。");
        Written = !TC.IsDecoding; if (_keys.Count == _capacity) return;
        if (!TC.IsDecoding && !_numbers.TryAdd(key, _keys.Count)) throw new InvalidOperationException("同じキーが 2 回あります。");
        _keys.Add(key);
    }
    internal bool Find(TKey key, out int n) => _numbers.TryGetValue(key, out n);
}
public sealed class ReferenceModel<TKey> : KeptBase where TKey : notnull
{
    readonly KeyNumbers<TKey> _keys; readonly IntModel _count; readonly SymbolModel _form; readonly NumberModel _number; long _version = -1;
    internal ReferenceModel(KeyNumbers<TKey> k, IntModel count, SymbolModel form, NumberModel number) { _keys = k; _count = count; _form = form; _number = number; }
    internal override void Reset() => _version = -1;
    /// 番号か null で書けたら true。false なら、呼んだ側が key を書く
    public bool TryCode<TC>(ref TC c, ref TKey? key, int context = 0) where TC : struct, IContextCoder, allows ref struct
    {
        bool none = key is null, ok = Core(ref c, ref key!, ref none, context); if (TC.IsDecoding && ok && none) key = default; return ok;
    }
    internal bool Core<TC>(ref TC c, ref TKey key, ref bool none, int context) where TC : struct, IContextCoder, allows ref struct
    {
        if (_version < 0)
        {
            if (!TC.IsDecoding && _keys.Count > 0 && !_keys.Written) throw new InvalidOperationException("読込みで作った番号表は、書込みに使えません。");
            _keys.Fixed = true; _version = _keys.Version; if (_count.Code(ref c, (ulong)_keys.Count) != (ulong)_keys.Count) throw new InvalidDataException("親の件数が、書いたときと違います。");
        }
        else if (_version != _keys.Version) throw new InvalidOperationException("番号表が途中で初期化されました。");
        int n = 0, form = _form.Code(ref c, TC.IsDecoding ? 0 : none ? 1 : _keys.Find(key, out n) ? 0 : 2, context);
        if (form == 0) { n = _number.Code(ref c, n, _keys.Count, context); key = _keys[n]; }
        none = form == 1; return form < 2;
    }
}
public static class ReferenceExtensions
{
    public static bool TryCode<TC, TKey>(this ReferenceModel<TKey> m, ref TC c, ref TKey? key, int context = 0) where TC : struct, IContextCoder, allows ref struct where TKey : struct
    { bool none = key is null; TKey k = key.GetValueOrDefault(); bool ok = m.Core(ref c, ref k, ref none, context); if (TC.IsDecoding && ok) key = none ? null : k; return ok; }
}
