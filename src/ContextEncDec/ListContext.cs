using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ContextEncDec;

/// <summary>一覧の書き方。件数の後に、要素を順に書く。計画の番号と上限は、要素のモデルのものを使う。</summary>
/// <typeparam name="T">要素の型。</typeparam>
public class ListContext<T> : ContextModel<List<T>>
{
    private const int FirstCapacity = 1024;

    private readonly IntModel _count;
    private readonly ContextModel<T> _item;

    /// <summary>要素のモデルを渡して作る。</summary>
    public ListContext(ContextModel<T> item)
    {
        _count = Integer();
        _item = Child(item);
    }

    /// <inheritdoc/>
    public override byte Plan => _item.Plan;

    /// <inheritdoc/>
    public override ContextLimits Limits => _item.Limits;

    /// <inheritdoc/>
    public override ContextModel<List<T>>? ForPlan(byte plan) => _item.ForPlan(plan) is { } old ? new ListContext<T>(old) : null;

    /// <inheritdoc/>
    public override List<T> Code<TC>(ref TC c, List<T> value)
    {
        if (!TC.IsDecoding)
        {
            ArgumentNullException.ThrowIfNull(value);
            _count.Code(ref c, (ulong)value.Count);
            foreach (var item in CollectionsMarshal.AsSpan(value)) _item.Code(ref c, item);
            return value;
        }

        ulong count = _count.Code(ref c, 0);
        c.Reserve((long)Math.Min(count, long.MaxValue), Unsafe.SizeOf<T>() + ContextCoder.ObjectBytes<T>());
        var list = new List<T>((int)Math.Min(count, FirstCapacity));      // 書かれた件数を信用せず、読めた分だけ広げる
        for (ulong i = 0; i < count; i++) list.Add(_item.Code(ref c, ContextCoder.Blank<T>()));
        return list;
    }
}

/// <summary>要素のモデルの型を指定して作る、一覧の書き方。</summary>
/// <typeparam name="T">要素の型。</typeparam>
/// <typeparam name="TItem">要素のモデルの型。</typeparam>
public class ListContext<T, TItem>() : ListContext<T>(new TItem()) where TItem : ContextModel<T>, new();
