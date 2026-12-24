# 仕様書の文章だけから作った実装(prototype/check10b_impl/ced.py)で、Follow、Counts、Within、SortedText、Reference の見本を作る。
# 使い方: python3 make_vectors2.py > vectors2.json
# Reference だけは ced.py にないので、仕様書 5.4 節から、ここに書き足した。Runs などの番号は ced.py と make_vectors.py のものを使う。
import json, random, sys
sys.dont_write_bytecode = True
import make_vectors as base
from ced import Arg, Bad, Counts, Dec, Enc, Flag, Follow, Frequent, Int, Runs, SortedText, within
M64 = (1 << 64) - 1


class Reference:
    def __init__(s, keys, style, ctx, L):
        s.keys = keys; s.count = Int(); s.has = Flag(ctx); s.begun = False
        s.num = {'Runs': lambda: Runs(L), 'Frequent': lambda: Frequent(L), 'Even': base.Even, 'Ascending': lambda: base.Ascending(ctx), 'Follow': lambda: Follow(L)}[style]()
    def code(s, c, key, x, form, first, size):
        if not s.begun:
            if s.count.code(c, len(s.keys)) != len(s.keys): raise Bad('parents')
            s.begun = True
        if form == 1 and not s.has.code(c, 0 if c.dec else key is not None, x): return None
        if form != 2: first = 0; size = len(s.keys)
        n = s.num.code(c, 0 if c.dec else s.keys.index(key) - first, size, x)
        return s.keys[first + n]


def run(c, specs, ops):
    m = []
    for s in specs:
        k = s[0]
        m.append(Counts() if k == 'c' else SortedText(s[1]) if k == 'o' else [] if k == 'k' else Reference(m[s[1]], s[2], s[3], s[4]) if k == 'p' else Follow(s[1]) if k == 'n' else None)
    out = []
    for k, i, x, v, e, t, mx in ops:
        if k == 'w': out.append(str(within(c, 0 if c.dec else int(v), int(mx))))
        elif k == 'b':
            m[i].begin(c, None if c.dec else [int(n) for n in t.split(',')], e); out.append('.')
        elif k == 'c':
            if m[i].t.total == 0: raise Bad('empty')
            out.append(str(m[i].code(c, 0 if c.dec else int(v))))
        elif k == 'o':
            b = m[i].code(c, None if c.dec else t.encode())
            try: out.append(b.decode().encode('utf-16-le').hex())
            except UnicodeDecodeError: raise Bad('utf8')
        elif k == 'k': m[i].append(t); out.append('.')
        elif k == 'n': out.append(str(m[i].code(c, 0 if c.dec else int(v), e, x)))
        else:
            r = m[i].code(c, t, x, e, int(mx) >> 32, int(mx) & 0xFFFFFFFF); out.append(None if r is None else r.encode('utf-16-le').hex())
    return out


R = random.Random(20261224)


def make(length):
    styles = ['Runs', 'Frequent', 'Even', 'Ascending', 'Follow']
    specs = [['c'], ['o', False], ['o', True], ['n', R.choice([1, 12, 16])], ['k']] + [['p', 4, st, 1 if st == 'Follow' else 2, R.choice([1, 4, 12])] for st in styles]
    n = R.choice([1, 2, 3, 40, 4096, 4097, 65535, 65536]); cycle = [R.randrange(n) for _ in range(R.randrange(1, 9))]
    keys = ['鍵%d' % i for i in range(R.choice([0, 1, 2, 17, 300]))]
    names = sorted({R.choice(['', 'a', '東京', '大阪', 'Contoso.Data.', 'Contoso.Web.', '🍺']) + R.choice(['', 'x', '都', 'Reader', 'Writer%d' % R.randrange(40)]) for _ in range(40)}, key=lambda z: z.encode())
    ops = [['k', 4, 0, '0', 0, z, '0'] for z in keys]; left = []; at = {1: 0, 2: 0}; asc = 0; step = 0
    for _ in range(length):
        k = R.randrange(6)
        if k == 0:
            mx = R.choice([0, 1, (1 << 30) - 1, 1 << 30, (1 << 30) + 1, (1 << 46) - 1, 1 << 46, M64 - 1, M64, base.any_size()])
            ops.append(['w', 0, 0, str(R.choice([0, mx, max(0, mx - 1), R.randint(0, mx), max(0, mx - R.getrandbits(20))])), 0, None, str(mx)])
        elif k == 1:
            if not any(left):
                left = [1 if step % 3 == 0 else R.randint(1, R.choice([1, 3, 1000])) for _ in range(R.randrange(1, 12))]; step += 1
                if sum(left) > 300: left = [min(z, 20) for z in left]
                ops.append(['b', 0, 0, '0', len(left), ','.join(map(str, left)), '0'])
            else:
                v = R.choices(range(len(left)), left)[0]; left[v] -= 1; ops.append(['c', 0, 0, str(v), 0, None, '0'])
        elif k in (2, 3):
            i = R.choice([1, 2]); ops.append(['o', i, 0, '0', 0, names[at[i] % len(names)], '0']); at[i] += 1
        elif k == 4: ops.append(['n', 3, 0, str(cycle[step % len(cycle)] if R.randrange(6) else R.randrange(n)), n, None, '0']); step += 1
        elif keys:
            i = R.randrange(5, 10); st = specs[i][2]; pick = R.randrange(len(keys)); form = R.randrange(3); mx = 0
            if st == 'Ascending': asc = pick = min(len(keys) - 1, asc + R.randrange(3)); form = min(form, 1)
            if st == 'Follow': pick = step % len(keys); form = min(form, 1)
            if form == 2: first = R.randint(0, pick); mx = first << 32 | R.randint(pick - first + 1, len(keys) - first)
            ops.append(['p', i, 0 if st == 'Follow' else R.randrange(2), '0', form, None if form == 1 and R.randrange(4) == 0 else keys[pick], str(mx)])
    return specs, ops


def main():
    cases = []; bad = good = 0
    for i in range(60):
        specs, ops = make(R.choice([0, 1, 2, 5, 20, 60, 200]))
        enc = Enc(); values = run(enc, specs, ops); data = enc.finish()
        dec = Dec(data + b'\x5a' * 3); assert run(dec, specs, ops) == values and dec.finish() == len(data)
        damaged = []
        for _ in range(25):
            x = bytearray(data); k = R.randrange(4)
            if k == 0: x = x[:R.randrange(len(x))]
            elif k == 1: x = bytearray(R.randbytes(R.randrange(1, 40)))
            else:
                for _ in range(R.randrange(1, 4)): x[R.randrange(len(x))] ^= 1 << R.randrange(8)
            x = bytes(x)
            try: d = Dec(x); got = base.digest(run(d, specs, ops)); used = d.finish(); good += 1
            except Bad: got = None; used = 0; bad += 1
            damaged.append([x.hex(), got, used])
        cases.append(dict(models=specs, ops=ops, hex=data.hex(), damaged=damaged))
    print('{"cases":[\n' + ',\n'.join(json.dumps(c, separators=(',', ':'), ensure_ascii=False) for c in cases) + '\n]}')
    print(f'{len(cases)} 件、壊した入力 {bad + good} 件(例外 {bad}、別の値として読める {good})', file=sys.stderr)


if __name__ == '__main__': main()
