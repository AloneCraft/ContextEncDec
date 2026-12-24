using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ContextEncDec;

/// <summary>次のレコードへ持ち越す値。1 通ごとに初期値へ戻る。</summary>
public sealed class Kept<T> : IResettable
{
    private readonly T _initial;

    /// <summary>覚えている値。値モデルの <c>Code</c> が返した値だけを入れる。配列や一覧は、中身を書き換えずに差し替える。</summary>
    public T Value;

    internal Kept(T initial) => Value = _initial = initial;

    long IResettable.WorkBytes => 0;

    void IResettable.Reset() => Value = _initial;
}

/// <summary>鍵ごとに覚える値。1 通ごとに空へ戻る。</summary>
public sealed class KeptMap<TKey, TValue> : IResettable where TKey : notnull
{
    private readonly Dictionary<TKey, TValue> _map = new(MixedKeys<TKey>.ForType);
    private readonly int _capacity;

    internal KeptMap(int capacity) => _capacity = capacity;

    /// <summary>覚えている値を引く。</summary>
    /// <returns>その鍵を覚えていれば true。</returns>
    public bool TryGet(TKey key, [MaybeNullWhen(false)] out TValue value) => _map.TryGetValue(key, out value);

    /// <summary>値を覚える。同じ鍵があれば置き換える。</summary>
    public void Set(TKey key, TValue value)
    {
        CollectionsMarshal.GetValueRefOrAddDefault(_map, key, out bool exists) = value;
        if (exists || _map.Count <= _capacity) return;
        _map.Clear();
        _map.Add(key, value);
    }

    long IResettable.WorkBytes => (long)_map.Capacity * (Unsafe.SizeOf<TKey>() + Unsafe.SizeOf<TValue>() + 16);

    void IResettable.Reset() => _map.Clear();
}

/// <summary>
/// 数値と enum の鍵を、起動ごとに変わる種で全けた混ぜる。
/// 相手が鍵を選んで、同じ場所に集め、探す時間を延ばすのを防ぐ。バイト列には影響しない。
/// </summary>
internal sealed class MixedKeys<TKey> : IEqualityComparer<TKey> where TKey : notnull
{
    private static readonly ulong s_add = Seed(), s_multiply = Seed() | 1;

    private static ulong Seed() => (ulong)Random.Shared.NextInt64(long.MinValue, long.MaxValue);

    /// <summary>混ぜる必要がない型(文字列など)なら null。</summary>
    public static IEqualityComparer<TKey>? ForType { get; } =
        typeof(TKey).IsPrimitive || typeof(TKey).IsEnum || typeof(TKey) == typeof(Half) || typeof(TKey) == typeof(decimal)
        || typeof(TKey) == typeof(DateTime) || typeof(TKey) == typeof(TimeSpan) ? new MixedKeys<TKey>() : null;

    public bool Equals(TKey? x, TKey? y) => EqualityComparer<TKey>.Default.Equals(x, y);

    public int GetHashCode(TKey key)
    {
        ulong bits = 0;
        // 等しいとみなされるのにビットが違う型は、先に同じ形へそろえる。
        if (typeof(TKey) == typeof(double)) bits = Bits((double)(object)key);
        else if (typeof(TKey) == typeof(float)) bits = Bits((float)(object)key);
        else if (typeof(TKey) == typeof(Half)) bits = Bits((double)(Half)(object)key);
        else if (typeof(TKey) == typeof(DateTime)) bits = (ulong)((DateTime)(object)key).Ticks;
        else if (typeof(TKey) == typeof(TimeSpan)) bits = (ulong)((TimeSpan)(object)key).Ticks;
        else if (typeof(TKey) == typeof(decimal)) return Mix((decimal)(object)key);
        else Unsafe.WriteUnaligned(ref Unsafe.As<ulong, byte>(ref bits), key);
        return Fold(bits, s_add);
    }

    // 0.0 と −0.0、いろいろな NaN は、それぞれ等しい。
    private static ulong Bits(double value) => value == 0 ? 0 : double.IsNaN(value) ? 1 : BitConverter.DoubleToUInt64Bits(value);

    // 1.0 と 1.00 は等しいので、末尾の 0 を落としてから混ぜる。
    private static int Mix(decimal value)
    {
        Span<int> parts = stackalloc int[4];
        decimal.GetBits(value / 1.0000000000000000000000000000m, parts);
        if (value == 0) parts.Clear();
        int first = Fold((ulong)(uint)parts[1] << 32 | (uint)parts[0], s_add);
        return Fold((ulong)(uint)parts[3] << 32 | (uint)parts[2], s_add ^ (ulong)(uint)first << 32 ^ (uint)first);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Fold(ulong bits, ulong add)
    {
        ulong high = Math.BigMul(bits ^ add, s_multiply, out ulong low);
        ulong mixed = high ^ low;
        return (int)(mixed >> 32 ^ mixed);
    }
}
