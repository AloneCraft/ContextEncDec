# 仕様書の文章だけから作った実装(prototype/check10b_impl/ced.py)で、突き合わせ用の見本を作る。
# 使い方: python3 make_vectors.py > vectors.json
# ced.py にない部品(Symbols、Text、Ascending)は、仕様書 5、5.2、5.4 節から、ここに書き足した。
import hashlib, json, os, random, sys
sys.dont_write_bytecode = True
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '../../../prototype/check10b_impl'))
from ced import Arg, Bad, Bytes, Cdf, Dec, Enc, Flag, Frequent, Int, Runs

M64 = (1 << 64) - 1


class Symbols:
    def __init__(s, kinds, ctx): s.kinds = kinds; s.ctx = ctx; s.hi = {}; s.lo = {}
    def code(s, c, v, x):
        if s.kinds <= 16: v = c.symbol(v, s.hi.setdefault(x, Cdf(s.kinds)))
        else:
            h = c.symbol(v >> 4, s.hi.setdefault(x, Cdf(-(-s.kinds // 16))))
            v = h << 4 | c.symbol(v & 15, s.lo.setdefault((x, h), Cdf(16)))
        if v >= s.kinds: raise Bad('symbol')
        return v


class Text:                                     # 値は UTF-16LE のバイト列か None
    def __init__(s, ctx, repeats):
        s.kind = Symbols(4, ctx); s.back = Int(ctx); s.length = Int(); s.bytes = Bytes(repeats)
        s.words = []; s.numbers = {}; s.chars = 0
    def code(s, c, v, x):
        k = n = 0; data = b''
        if not c.dec:
            if v is None: k = 3
            elif v in s.numbers: k = 0
            else:
                try: data = v.decode('utf-16-le').encode('utf-8'); k = 1
                except UnicodeDecodeError: data = v; k = 2
        k = s.kind.code(c, k, x)
        if k == 3: return None
        if k == 0:
            b = s.back.code(c, 0 if c.dec else len(s.words) - 1 - s.numbers[v], x)
            if b >= len(s.words): raise Bad('back')
            return s.words[len(s.words) - 1 - b]
        n = s.length.code(c, len(data))
        data = s.bytes.code(c, data, n)
        if k == 2:
            if n % 2: raise Bad('odd')
            v = data
        else:
            try: v = data.decode('utf-8').encode('utf-16-le')
            except UnicodeDecodeError: raise Bad('utf8')
        if v in s.numbers: raise Bad('twice')
        if len(s.words) >= 65536 or s.chars > 4194304: s.words = []; s.numbers = {}; s.chars = 0
        s.numbers[v] = len(s.words); s.words.append(v); s.chars += len(v) // 2
        return v


class Ascending:
    def __init__(s, ctx): s.step = Int(ctx * 3); s.prev = -1; s.last = 2
    def code(s, c, v, n, x):
        if n == 1: s.prev = 0; return 0
        base = max(s.prev, 0)
        d = s.step.code(c, 0 if c.dec else v - base, x * 3 + s.last)
        if base + d >= n: raise Bad('number')
        s.last = min(d, 2); s.prev = base + d
        return s.prev


class Even:
    def code(s, c, v, n, x): return c.uniform(v, n)


def build(spec):
    k = spec[0]
    if k == 'y': return Symbols(spec[1], spec[2])
    if k == 'f': return Flag(spec[1])
    if k == 'i': return Int(spec[1])
    if k == 't': return Text(spec[1], spec[2])
    return {'Runs': lambda: Runs(spec[3]), 'Frequent': lambda: Frequent(spec[3]), 'Even': Even, 'Ascending': lambda: Ascending(spec[2])}[spec[1]]()


def run(c, specs, ops):                         # 符号化でも復号でも、値の列を返す
    models = [build(s) for s in specs]; out = []
    for k, m, x, v, e in ops:
        if k == 'r': out.append(str(c.raw(0 if c.dec else int(v), e)))
        elif k == 'u': out.append(str(c.uniform(0 if c.dec else int(v), e)))
        elif k == 'y': out.append(str(models[m].code(c, 0 if c.dec else int(v), x)))
        elif k == 'f': out.append(str(models[m].code(c, 0 if c.dec else int(v), x)))
        elif k == 'i': out.append(str(models[m].code(c, 0 if c.dec else int(v), x)))
        elif k == 's': out.append(str(models[m].signed(c, 0 if c.dec else int(v), x)))
        elif k == 'n': out.append(str(models[m].code(c, 0 if c.dec else int(v), e, x)))
        else:
            t = models[m].code(c, None if c.dec or v is None else bytes.fromhex(v), x)
            out.append(None if t is None else t.hex())
    return out


R = random.Random(20260101)


def any_size():
    b = R.randrange(65)
    return R.getrandbits(b) if b else 0


def word(pool):
    k = R.randrange(9)
    if k == 0: return None
    if k <= 2 and pool: return R.choice(pool)
    if k == 3: s = [R.randrange(65536) for _ in range(R.randrange(9))]
    elif k == 4: s = [0x3042 + R.randrange(80) for _ in range(R.randrange(12))]
    elif k == 5: s = [ord(z) for z in 'https://example.com/%d/index.html' % R.randrange(30)]
    elif k == 6: s = [0xD83C, 0xDF7A] * R.randrange(4) + [0x20]
    else: s = [97 + R.randrange(26) for _ in range(R.randrange(8))]
    w = b''.join(z.to_bytes(2, 'little') for z in s).hex(); pool.append(w)
    return w


def make(length):
    specs = [['y', R.choice([1, 2, 3, 16]), R.randrange(1, 4)], ['y', R.choice([17, 40, 255, 256]), 2], ['f', 3], ['i', 3],
             ['t', 2, False], ['t', 1, True]] + [['n', style, 2, R.choice([1, 4, 12, 16])] for style in ('Runs', 'Frequent', 'Even', 'Ascending')]
    pools = {4: [], 5: []}; asc = 0; at = {6: 0, 7: 0, 8: 0}; ops = []
    count = R.choice([1, 2, 3, 4, 5, 255, 256, 257, 65535, 65536, 65537, 1 << 20, (1 << 31) - 1])
    for _ in range(length):
        m = R.randrange(-3, len(specs))
        if m < 0:
            if m == -1: n = R.randrange(1, 33); ops.append(['r', 0, 0, str(R.getrandbits(n)), n])
            elif m == -2: n = R.choice([1, 2, 7, 65535, 65536, 65537, R.randrange(1, 1 << 31), (1 << 31) - 1]); ops.append(['u', 0, 0, str(R.choice([0, n - 1, R.randrange(n)])), n])
            else: ops.append(['s', 3, R.randrange(3), str(R.choice([-1, 1]) * (any_size() >> 1) if R.randrange(20) else -(1 << 63)), 0])
            continue
        k = specs[m][0]
        if k == 'y': ops.append(['y', m, R.randrange(specs[m][2]), str(R.randrange(specs[m][1]) if R.randrange(3) == 0 else 0), 0])
        elif k == 'f': ops.append(['f', m, R.randrange(3), str(int(R.randrange(10) == 0)), 0])
        elif k == 'i': ops.append(['i', m, R.randrange(3), str(R.choice([0, 1, M64, any_size()])), 0])
        elif k == 't': ops.append(['t', m, R.randrange(specs[m][1]), word(pools[m]), 0])
        elif m == 9:
            asc = min(count - 1, asc + R.choice([0, 0, 1, 2, R.randrange(count) // 20])); ops.append(['n', m, R.randrange(2), str(asc), count])
        else:
            n = count if R.randrange(4) else R.choice([1, 2, 3, 100, count])
            v = [at[m], at[m] + 1, R.randrange(n), 0, n - 1][R.randrange(5)]; v = min(v, n - 1); at[m] = v
            ops.append(['n', m, R.randrange(2), str(v), n])
    return specs, ops


def digest(values): return hashlib.sha256('\n'.join('-' if v is None else v for v in values).encode()).hexdigest()[:16]


def main():
    cases = []; bad = good = 0
    for i in range(60):
        specs, ops = make(R.choice([0, 1, 2, 5, 20, 60, 200]))
        enc = Enc(); values = run(enc, specs, ops); data = enc.finish()
        dec = Dec(data + b'\xa5' * 3); assert run(dec, specs, ops) == values and dec.finish() == len(data)
        damaged = []
        for _ in range(25):
            x = bytearray(data)
            k = R.randrange(4)
            if k == 0: x = x[:R.randrange(len(x))]
            elif k == 1: x = bytearray(R.randbytes(R.randrange(1, 40)))
            else:
                for _ in range(R.randrange(1, 4)): x[R.randrange(len(x))] ^= 1 << R.randrange(8)
            x = bytes(x)
            try: d = Dec(x); got = digest(run(d, specs, ops)); used = d.finish(); good += 1
            except Bad: got = None; used = 0; bad += 1
            damaged.append([x.hex(), got, used])
        cases.append(dict(models=specs, ops=ops, hex=data.hex(), damaged=damaged))
    print('{"cases":[\n' + ',\n'.join(json.dumps(c, separators=(',', ':')) for c in cases) + '\n]}')
    print(f'{len(cases)} 件、壊した入力 {bad + good} 件(例外 {bad}、別の値として読める {good})', file=sys.stderr)


if __name__ == '__main__': main()
