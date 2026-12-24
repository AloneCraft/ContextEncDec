p='lib/Models.cs'; s=open(p,encoding='utf-8-sig').read()
a="    /// <summary>同じ型を含む型(木など)で"
assert s.count(a)==1
s=s.replace(a,'''    protected NumberModel Number(NumberStyle style = NumberStyle.Runs, int contexts = 1, int learnedBits = 12)
    {
        if (learnedBits is < 1 or > 16) throw new ArgumentOutOfRangeException(nameof(learnedBits));
        var m = new NumberModel(style, contexts, learnedBits,
            style == NumberStyle.Runs ? Symbols(3, contexts * 3) : default,
            style is NumberStyle.Runs or NumberStyle.Frequent ? Flag(contexts << learnedBits) : default,
            style == NumberStyle.Ascending ? Integer(contexts * 3) : default);
        _kept.Add(m); return m;
    }
    protected KeyNumbers<TKey> Keys<TKey>(int capacity = 1 << 20, IEqualityComparer<TKey>? comparer = null) where TKey : notnull { var k = new KeyNumbers<TKey>(capacity, comparer); _kept.Add(k); return k; }
    protected ReferenceModel<TKey> Reference<TKey>(KeyNumbers<TKey> keys, NumberStyle style = NumberStyle.Runs, int contexts = 1, int learnedBits = 12) where TKey : notnull
    { var r = new ReferenceModel<TKey>(keys, Integer(), Symbols(3, contexts), Number(style, contexts, learnedBits)); _kept.Add(r); return r; }

'''+a)
open(p,'w',encoding='utf-8').write(s)
