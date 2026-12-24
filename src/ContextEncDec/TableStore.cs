using System.Runtime.CompilerServices;

namespace ContextEncDec;

/// <summary>
/// 1 つのモデルが持つ、同じ種類の確率表の集まり。
/// 宣言のときの初期値(出発点)と、学習中の表を別に持ち、使った表だけを出発点へ戻す。
/// </summary>
internal struct TableStore<T>() where T : unmanaged
{
    private T[] _start = [];
    private T[] _live = [];          // Seal までは空。使おうとすると気づける
    private int[] _touched = [];     // 使った表の番号。あふれたら、全部を戻す
    private int _touchedCount;

    /// <summary>宣言した表の数。</summary>
    public int Count { get; private set; }

    /// <summary>1 通の始まりに使う表(出発点)。</summary>
    public readonly ReadOnlySpan<T> Start => _start.AsSpan(0, Count);

    /// <summary>同じ初期値の表を続けて宣言し、先頭の番号を返す。</summary>
    public int Declare(int count, T initial)
    {
        int first = Count, end = checked(first + count);
        if (_start.Length < end) Array.Resize(ref _start, (int)Math.Max(end, Math.Min(_start.Length * 2L, Array.MaxLength)));
        _start.AsSpan(first, count).Fill(initial);
        Count = end;
        return first;
    }

    /// <summary>宣言を締め切り、使える状態にする。</summary>
    public void Seal()
    {
        Array.Resize(ref _start, Count);
        _live = _start.AsSpan().ToArray();
        _touched = Count == 0 ? [] : new int[Math.Max(64, Count / 4)];
    }

    /// <summary>出発点へ戻す。費用は表の総量ではなく、使った量で決まる。</summary>
    public void Reset()
    {
        if (_touchedCount < _touched.Length)
            foreach (int i in _touched.AsSpan(0, _touchedCount)) _live[i] = _start[i];
        else
            _start.CopyTo(_live, 0);
        _touchedCount = 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref T At(int i)
    {
        var live = _live;
        if ((uint)i >= (uint)live.Length) ThrowNotReady();
        int n = _touchedCount;
        var touched = _touched;
        if ((uint)n < (uint)touched.Length) { touched[n] = i; _touchedCount = n + 1; }
        return ref live[i];
    }

    private static void ThrowNotReady() =>
        throw new InvalidOperationException("初期化していないモデルです。中で使うモデルは Child で登録し、書く前と読む前に Reset を呼んでください。");
}
