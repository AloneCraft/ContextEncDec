using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;

namespace ContextEncDec.Archiver;

/// <summary>位置を順に進めながら、同じ並びの候補を出すもの。</summary>
internal interface IMatches
{
    /// <summary>今の位置の候補を (長さ, 距離 − 1) の組で入れ、1 つ進む。長さは必ず増える順。</summary>
    int Next(Span<(int Length, int Distance)> found);

    void Skip(int count);
}

/// <summary>前に出た同じ並びを、二分木で探す。長さごとに、一番近い場所を返す。</summary>
internal sealed class MatchFinder(byte[] data, int depth) : IMatches
{
    public const int MaxLength = 273;

    private const int HashBits = 20, Ahead = 8;

    private readonly int[] _near2 = new int[1 << 16], _near3 = new int[1 << 16], _root = new int[1 << HashBits];   // 位置 + 1。0 は「なし」
    private readonly int[] _sons = new int[2 * data.Length];
    private int _at;

    public int Next(Span<(int Length, int Distance)> found) => Step(found, true);

    public void Skip(int count)
    {
        while (count-- > 0) Step(default, false);
    }

    private int Step(Span<(int Length, int Distance)> found, bool want)
    {
        int at = _at++, limit = Math.Min(MaxLength, data.Length - at), count = 0, best = 1;
        if (limit < 4) return 0;
        ref byte d = ref MemoryMarshal.GetArrayDataReference(data);
        uint four = Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref d, at));
        uint h2 = four & 0xFFFF, h3 = (four << 8) * 0x9E3779B1 >> 16, h4 = four * 0x9E3779B1 >> 32 - HashBits;
        int p2 = _near2[h2] - 1, p3 = _near3[h3] - 1, node = _root[h4] - 1;
        _near2[h2] = _near3[h3] = _root[h4] = at + 1;
        if (want)
        {
            if (p2 >= 0) { best = Length(ref d, p2, at, 0, limit); found[count++] = (best, at - p2 - 1); }
            if (p3 >= 0 && p3 != p2)
            {
                int n = Length(ref d, p3, at, 0, limit);
                if (n > best && n >= 3) { best = n; found[count++] = (n, at - p3 - 1); }
            }
        }

        ref int sons = ref MemoryMarshal.GetArrayDataReference(_sons);
        if (Sse.IsSupported && limit >= Ahead + 4) Prefetch(ref d, ref sons, at);

        int left = at * 2 + 1, right = at * 2, leftLength = 0, rightLength = 0;
        for (int i = depth; ; i--)
        {
            if (node < 0 || i == 0) { Unsafe.Add(ref sons, left) = Unsafe.Add(ref sons, right) = 0; return count; }
            ref int pair = ref Unsafe.Add(ref sons, node * 2);
            int n = Length(ref d, node, at, Math.Min(leftLength, rightLength), limit);
            if (want && n > best) { best = n; found[count++] = (n, at - node - 1); }
            if (n == limit)
            {
                Unsafe.Add(ref sons, right) = pair;
                Unsafe.Add(ref sons, left) = Unsafe.Add(ref pair, 1);
                return count;
            }
            if (Unsafe.Add(ref d, node + n) < Unsafe.Add(ref d, at + n)) { Unsafe.Add(ref sons, right) = node + 1; right = node * 2 + 1; node = Unsafe.Add(ref pair, 1) - 1; rightLength = n; }
            else { Unsafe.Add(ref sons, left) = node + 1; left = node * 2; node = pair - 1; leftLength = n; }
        }
    }

    /// <summary>少し先の位置で要る場所を、先にキャッシュへ呼んでおく。結果は変わらない。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private unsafe void Prefetch(ref byte d, ref int sons, int at)
    {
        ref int root = ref MemoryMarshal.GetArrayDataReference(_root);
        Sse.Prefetch0(Unsafe.AsPointer(ref Unsafe.Add(ref root, Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref d, at + Ahead)) * 0x9E3779B1 >> 32 - HashBits)));
        int next = Unsafe.Add(ref root, Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref d, at + Ahead / 2)) * 0x9E3779B1 >> 32 - HashBits) - 1;
        if (next < 0) return;
        Sse.Prefetch0(Unsafe.AsPointer(ref Unsafe.Add(ref sons, next * 2)));
        Sse.Prefetch0(Unsafe.AsPointer(ref Unsafe.Add(ref d, next)));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Length(ref byte d, int a, int b, int n, int limit)
    {
        while (n + 8 <= limit)
        {
            ulong x = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref d, a + n)) ^ Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref d, b + n));
            if (x != 0) return n + (System.Numerics.BitOperations.TrailingZeroCount(x) >> 3);
            n += 8;
        }
        while (n < limit && Unsafe.Add(ref d, a + n) == Unsafe.Add(ref d, b + n)) n++;
        return n;
    }
}

/// <summary>別のスレッドで先回りして探しておく。CPU が余っているときに使う。</summary>
internal sealed class MatchesAhead : IMatches, IDisposable
{
    private const int Positions = 8192, Waiting = 8;

    private readonly BlockingCollection<int[]> _ready = new(Waiting);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _search;
    private int[] _now = [];
    private int _read;

    public MatchesAhead(byte[] data, int depth) => _search = Task.Factory.StartNew(() => Search(new MatchFinder(data, depth), data.Length), _stop.Token, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    /// <summary>位置ごとに、候補の数と、その数だけの (長さ, 距離) を並べる。</summary>
    private void Search(MatchFinder finder, int length)
    {
        try
        {
            var found = new (int Length, int Distance)[MatchFinder.MaxLength + 2];
            var list = new List<int>(Positions * 8);
            for (int at = 0; at < length;)
            {
                list.Clear();
                for (int end = Math.Min(length, at + Positions); at < end; at++)
                {
                    int count = finder.Next(found);
                    list.Add(count);
                    for (int i = 0; i < count; i++) { list.Add(found[i].Length); list.Add(found[i].Distance); }
                }
                _ready.Add([.. list], _stop.Token);
            }
        }
        finally { _ready.CompleteAdding(); }             // 失敗したときも、待っている側を止めたままにしない
    }

    public int Next(Span<(int Length, int Distance)> found)
    {
        if (_read == _now.Length) Take();
        int count = _now[_read++];
        for (int i = 0; i < count; i++, _read += 2) found[i] = (_now[_read], _now[_read + 1]);
        return count;
    }

    public void Skip(int count)
    {
        while (count-- > 0)
        {
            if (_read == _now.Length) Take();
            _read += 1 + 2 * _now[_read];
        }
    }

    private void Take()
    {
        if (!_ready.TryTake(out var next, Timeout.Infinite))
        {
            _search.GetAwaiter().GetResult();            // 探す側の例外を、そのまま伝える
            throw new InvalidOperationException("探す位置が、データの終わりを越えました。");
        }
        (_now, _read) = (next, 0);
    }

    public void Dispose()
    {
        _stop.Cancel();
        try { _search.Wait(); }
        catch (AggregateException) { }                   // 途中でやめただけ。本当の失敗は Take で伝えてある
        _stop.Dispose();
        _ready.Dispose();
    }
}
