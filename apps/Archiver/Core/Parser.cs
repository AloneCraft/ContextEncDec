using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ContextEncDec.Archiver;

/// <summary>
/// 書く側だけの仕事。どこを文字で、どこを並びで書くと一番短いかを、今の出やすさから見積もって選ぶ。
/// 選び方を変えても、読む側は変わらない。
/// </summary>
internal sealed class Parser : IDisposable
{
    private const int Window = 4096, Enough = 160, Depth = 48, Infinite = int.MaxValue / 2;
    private const int Refresh = 1024;             // 見積もりの表を作り直す間隔(バイト)。毎回作ると遅く、大きさはほとんど変わらない
    private const int Triples = 2;                // 「並び + 1 文字 + 同じ距離」を試す、長いほうからの候補の数

    // 64 = 1 ビット。学習の式は、本体の Flag と同じ。
    private static readonly ushort[] s_cost = [.. Enumerable.Range(0, 4096).Select(p => (ushort)Math.Round(-Math.Log2((p + 0.5) / 4096) * 64))];
    private static ReadOnlySpan<byte> Rate => [1, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 4, 4, 4, 4, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 6];

    private struct Node
    {
        public int Cost, Back, Length, From;     // Back から Length 進んで来た。Length が負なら「並び + 1 文字 + 最近の距離」の 3 つ組
        public int First, Last;
        public LzState State;
    }

    private readonly byte[] _data;
    private readonly Tuning _tuning;
    private readonly LzContext _model;
    private readonly ushort[] _zero;
    private readonly byte[] _seen;
    private readonly IMatches _finder;
    private readonly Action<int>? _advance;
    private readonly Node[] _nodes = new Node[Window + 2 * MatchFinder.MaxLength + 8];
    private readonly (int Length, int Distance)[] _found = new (int, int)[MatchFinder.MaxLength + 2];
    private readonly List<Token> _tokens = [];
    private int _next, _at, _refresh;
    private LzState _state;

    private readonly int[] _matchLength = new int[Layout.Places * 272], _repLength = new int[Layout.Places * 272];
    private readonly int[] _slot = new int[4 * 64], _near = new int[4 * 128], _align = new int[16];

    public Parser(byte[] data, Tuning tuning, LzContext model, Action<int>? advance, bool ahead)
    {
        _advance = advance;
        (_data, _tuning, _model) = (data, tuning, model);
        _zero = new ushort[LzContext.FlagCount(tuning)];
        _seen = new byte[_zero.Length];
        Array.Fill(_zero, (ushort)32768);
        _finder = ahead ? new MatchesAhead(data, Depth) : new MatchFinder(data, Depth);
    }

    public void Dispose() => (_finder as IDisposable)?.Dispose();

    public Token Next()
    {
        if (_next == _tokens.Count) { _tokens.Clear(); _next = 0; Plan(); }
        return _tokens[_next++];
    }

    public void Learn(int table, int bit)
    {
        int n = _seen[table], p = _zero[table], rate = Rate[n];
        _zero[table] = (ushort)(bit == 0 ? p + (65535 - p >> rate) : p - (p >> rate));
        if (n < 31) _seen[table]++;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int Cost(int table, int bit)
    {
        // 一番多く呼ばれる所なので、範囲の検査を省く。表の番号は、この型の中だけで決まる。
        int zero = Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(_zero), table);
        return Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(s_cost), (bit == 0 ? zero : 65535 - zero) >> 4);
    }

    private int TreeCost(int table, int bits, int value)
    {
        int m = 1, sum = 0;
        for (int k = bits - 1; k >= 0; k--) { int b = value >> k & 1; sum += Cost(table + m, b); m = m << 1 | b; }
        return sum;
    }

    private int TreeUpCost(int table, int bits, int value)
    {
        int m = 1, sum = 0;
        for (int k = 0; k < bits; k++) { int b = value >> k & 1; sum += Cost(table + m, b); m = m << 1 | b; }
        return sum;
    }

    private void Prepare()
    {
        for (int kind = 0; kind < 2; kind++)
        {
            int table = kind == 0 ? Layout.MatchLength : Layout.RepLength;
            int[] to = kind == 0 ? _matchLength : _repLength;
            int low = Cost(table, 0), mid = Cost(table, 1) + Cost(table + 1, 0), high = Cost(table, 1) + Cost(table + 1, 1);
            for (int place = 0; place < 1 << _tuning.PlaceBits; place++)
                for (int n = 0; n < 272; n++)
                    to[place * 272 + n] = n < 8 ? low + TreeCost(table + 2 + place * 16, 3, n)
                        : n < 16 ? mid + TreeCost(table + 10 + place * 16, 3, n - 8)
                        : place > 0 ? to[n] : high + TreeCost(table + 2 + Layout.Places * 16, 8, n - 16);
        }
        for (int l = 0; l < 4; l++)
        {
            for (int s = 0; s < 64; s++) _slot[l * 64 + s] = TreeCost(Layout.Slot + l * 64, 6, s) + (s < 14 ? 0 : ((s >> 1) - 5) * 64);
            for (int d = 0; d < 128; d++)
            {
                int s = LzContext.SlotOf(d), bits = (s >> 1) - 1, start = (2 | s & 1) << Math.Max(bits, 0);
                _near[l * 128 + d] = _slot[l * 64 + s] + (s < 4 ? 0 : TreeUpCost(Layout.Special + start - s, bits, d - start));
            }
        }
        for (int i = 0; i < 16; i++) _align[i] = TreeUpCost(Layout.Align, 4, i);
    }

    private int DistanceCost(int length, int distance)
    {
        int l = Math.Min(length - 2, 3);
        return distance < 128 ? _near[l * 128 + distance] : _slot[l * 64 + LzContext.SlotOf(distance)] + _align[distance & 15];
    }

    private int LiteralCost(int at, in LzState s)
    {
        int table = LzContext.LiteralTable(_tuning, _data, at), value = _data[at], m = 1, k = 7, sum = Cost(Layout.IsMatch + s.State * Layout.Places + Place(at), 0);
        if (s.State >= 7)
        {
            int expected = _data[at - s.Rep0 - 1];
            for (; k >= 0; k--)
            {
                int guess = expected >> k & 1, bit = value >> k & 1;
                sum += Cost(table + ((1 + guess) << 8) + m, bit);
                m = m << 1 | bit;
                if (bit != guess) { k--; break; }
            }
        }
        for (; k >= 0; k--) { int bit = value >> k & 1; sum += Cost(table + m, bit); m = m << 1 | bit; }
        return sum;
    }

    private int Place(int at) => at & (1 << _tuning.PlaceBits) - 1;

    private int RepCost(int state, int place, int which)
    {
        int sum = Cost(Layout.IsMatch + state * Layout.Places + place, 1) + Cost(Layout.IsRep + state, 1);
        if (which == 0) return sum + Cost(Layout.IsRep0 + state, 0) + Cost(Layout.Rep0Long + state * Layout.Places + place, 1);
        sum += Cost(Layout.IsRep0 + state, 1);
        if (which == 1) return sum + Cost(Layout.IsRep1 + state, 0);
        return sum + Cost(Layout.IsRep1 + state, 1) + Cost(Layout.IsRep2 + state, which - 2);
    }

    private static int Rep(in LzState s, int i) => i switch { 0 => s.Rep0, 1 => s.Rep1, 2 => s.Rep2, _ => s.Rep3 };

    private static LzState After(LzState s, int length, int from)
    {
        if (from < 0) s.State = Layout.AfterLiteral(s.State);
        else if (from >= 4) { (s.Rep3, s.Rep2, s.Rep1, s.Rep0) = (s.Rep2, s.Rep1, s.Rep0, from - 4); s.State = Layout.AfterMatch(s.State); }
        else if (length == 1) s.State = Layout.AfterShort(s.State);
        else
        {
            if (from == 1) (s.Rep0, s.Rep1) = (s.Rep1, s.Rep0);
            else if (from == 2) (s.Rep0, s.Rep1, s.Rep2) = (s.Rep2, s.Rep0, s.Rep1);
            else if (from == 3) (s.Rep0, s.Rep1, s.Rep2, s.Rep3) = (s.Rep3, s.Rep0, s.Rep1, s.Rep2);
            s.State = Layout.AfterRep(s.State);
        }
        return s;
    }

    /// <summary>しばらく先までの一番短い書き方を決め、その分の見積もりを学習で更新する。</summary>
    private void Plan()
    {
        if (_at >= _refresh) { Prepare(); _refresh = _at + Refresh; }
        Node[] nodes = _nodes;
        ref byte d = ref MemoryMarshal.GetArrayDataReference(_data);
        nodes[0] = new Node { Cost = 0, State = _state };
        int reach = 0, i = 0;
        Token last = default;
        Span<int> reps = stackalloc int[4];
        for (; ; i++)
        {
            int at = _at + i, left = _data.Length - at;
            ref Node here = ref nodes[i];
            if (i > 0)
            {
                if (here.Length > 0) here.State = After(nodes[here.Back].State, here.Length, here.From);
                else
                {
                    var s0 = After(nodes[here.Back].State, here.First, here.From);
                    here.State = After(After(s0, 1, -1), here.Last, 0);
                }
                if (i == reach || i >= Window) break;            // どの書き方でもここを通るか、見通しの終わりに来た
            }
            LzState s = here.State;
            int cost = here.Cost, place = Place(at), limit = Math.Min(left, MatchFinder.MaxLength);
            int count = _finder.Next(_found), longest = count > 0 ? _found[count - 1].Length : 0;

            int bestRep = 0, bestRepLength = 0;
            for (int r = 0; r < 4; r++)
            {
                int rep = Rep(s, r);
                reps[r] = rep < at ? MatchFinder.Length(ref d, at - rep - 1, at, 0, limit) : 0;
                if (reps[r] > bestRepLength) (bestRep, bestRepLength) = (r, reps[r]);
            }
            if (bestRepLength >= Enough) { last = new Token(bestRepLength, bestRep); break; }
            if (longest >= Enough) { last = new Token(longest, _found[count - 1].Distance + 4); break; }

            Extend(ref reach, i + Math.Max(1, Math.Max(longest, bestRepLength)));
            Offer(i + 1, cost + LiteralCost(at, s), i, 1, -1);
            if (s.Rep0 < at && _data[at] == _data[at - s.Rep0 - 1])
                Offer(i + 1, cost + Cost(Layout.IsMatch + s.State * Layout.Places + place, 1) + Cost(Layout.IsRep + s.State, 1) + Cost(Layout.IsRep0 + s.State, 0) + Cost(Layout.Rep0Long + s.State * Layout.Places + place, 0), i, 1, 0);

            for (int r = 0; r < 4; r++)
            {
                if (reps[r] < 2) continue;
                int b = cost + RepCost(s.State, place, r);
                for (int l = 2; l <= reps[r]; l++) Offer(i + l, b + _repLength[place * 272 + l - 2], i, l, r);
                Triple(ref reach, i, at, s, reps[r], r, Rep(s, r), b + _repLength[place * 272 + reps[r] - 2]);
            }
            if (count > 0)
            {
                int b = cost + Cost(Layout.IsMatch + s.State * Layout.Places + place, 1) + Cost(Layout.IsRep + s.State, 0), l = 2;
                for (int k = 0; k < count; k++)
                {
                    var (length, distance) = _found[k];
                    for (; l <= length && l < 5; l++) Offer(i + l, b + _matchLength[place * 272 + l - 2] + DistanceCost(l, distance), i, l, distance + 4);
                    if (l <= length)
                    {
                        int far = b + DistanceCost(5, distance);         // 長さが 5 以上なら、距離の値段は同じ
                        var prices = _matchLength.AsSpan(place * 272, 272);
                        for (; l <= length; l++) Offer(i + l, far + prices[l - 2], i, l, distance + 4);
                    }
                    if (k >= count - Triples) Triple(ref reach, i, at, s, length, distance + 4, distance, b + _matchLength[place * 272 + length - 2] + DistanceCost(length, distance));
                }
            }
        }

        // 終点から逆にたどって、前から順に並べ直す。
        int first = _tokens.Count;
        for (int n = i; n > 0; n = nodes[n].Back)
        {
            ref Node node = ref nodes[n];
            if (node.Length > 0) { _tokens.Add(new Token(node.Length, node.From)); continue; }
            _tokens.Add(new Token(node.Last, 0));
            _tokens.Add(new Token(1, -1));
            _tokens.Add(new Token(node.First, node.From));
        }
        _tokens.Reverse(first, _tokens.Count - first);
        if (last.Length > 0) { _tokens.Add(last); _finder.Skip(last.Length - 1); }
        int before = _at;
        foreach (var token in _tokens) { _model.Learn(this, _data, _at, ref _state, token); _at += token.Length; }
        _advance?.Invoke(_at - before);
    }

    private void Extend(ref int reach, int to) { while (reach < to) _nodes[++reach].Cost = Infinite; }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Offer(int to, int cost, int back, int length, int from)
    {
        ref Node n = ref _nodes[to];
        if (cost >= n.Cost) return;
        (n.Cost, n.Back, n.Length, n.From) = (cost, back, length, from);
    }

    /// <summary>並びの後に 1 文字だけ違い、また同じ距離で続く場合を、まとめて試す。表や似たコードで多い。</summary>
    private void Triple(ref int reach, int i, int at, in LzState s, int length, int from, int distance, int cost)
    {
        int next = at + length + 1, limit = Math.Min(_data.Length - next, MatchFinder.MaxLength - length - 1);
        if (limit < 2) return;
        int more = MatchFinder.Length(ref MemoryMarshal.GetArrayDataReference(_data), next - distance - 1, next, 0, limit);
        if (more < 2) return;
        var mid = After(s, length, from);
        cost += LiteralCost(next - 1, mid);
        int state = Layout.AfterLiteral(mid.State), place = Place(next);
        cost += RepCost(state, place, 0) + _repLength[place * 272 + more - 2];
        int to = i + length + 1 + more;
        Extend(ref reach, to);
        ref Node n = ref _nodes[to];
        if (cost >= n.Cost) return;
        (n.Cost, n.Back, n.Length, n.From, n.First, n.Last) = (cost, i, -1, from, length, more);
    }
}
