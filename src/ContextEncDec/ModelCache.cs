namespace ContextEncDec;

/// <summary>
/// MemoryPack や ApexPack の整形器が使う、スレッドごとに 1 個のモデル。
/// 整形器は全スレッドで共有されるので、学習の状態をここに置く(仕様書 7.2 節)。
/// </summary>
internal sealed class ModelCache<T, TModel> where TModel : ContextModel<T>, new()
{
    private const long MaxWorkBytes = 4 << 20;

    [ThreadStatic] private static ModelCache<T, TModel>? t_free;

    private readonly TModel _model = new();
    private Dictionary<byte, ContextModel<T>>? _older;       // ForPlan が返した、古い計画のモデル

    /// <summary>今の計画で書くモデル。</summary>
    public TModel Model => _model;

    /// <summary>借りる。使っている間に同じスレッドでもう一度呼ばれたら、新しく作る。</summary>
    public static ModelCache<T, TModel> Rent()
    {
        var cache = t_free;
        if (cache is null) return new ModelCache<T, TModel>();
        t_free = null;
        return cache;
    }

    /// <summary>例外のときも必ず返す。大きい 1 通のために作業用の領域が広がっていたら、持ち続けずに捨てる。</summary>
    public void Return()
    {
        long bytes = _model.WorkBytes;
        if (_older is not null) foreach (var model in _older.Values) bytes += model.WorkBytes;
        if (bytes <= MaxWorkBytes) t_free = this;
    }

    /// <summary>データに書かれた番号の計画を読むモデルを選ぶ。</summary>
    public ContextModel<T> Select(byte plan)
    {
        if (plan == _model.Plan) return _model.Select(plan);
        if (_older is not null && _older.TryGetValue(plan, out var model)) return model;
        model = _model.Select(plan);
        (_older ??= []).Add(plan, model);
        return model;
    }

    /// <summary>計画番号 0(null)を読んだときの値。null のない型なら、壊れた入力とみなす。</summary>
    public static T? Null()
    {
        if (default(T) is not null) Throw.Corrupt("null にならない値が null です。");
        return default;
    }
}
