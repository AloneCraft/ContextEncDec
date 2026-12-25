// ContextEncDec の計算を、ブラウザーでそのまま行う部品。仕様書 5.1、5.2、6 章、7.3 節と同じ式を使う。
// 同じデータと同じヒントなら、ライブラリと 1 バイトも違わない結果になる(tools/check-lessons.mjs で確かめる)。
// 説明用なので、速さは考えていない。
globalThis.ContextCodec = (() => {
  "use strict";
  const MASK = (1n << 64n) - 1n, TOP = 1n << 32n, WORD = TOP - 1n;

  // ---- 予想表(仕様書 6.2 節) ----
  /** 学習回数から、表を動かす強さを決める。小さいほど大きく動かす。 */
  const rate = (n) => Math.min(6, Math.floor(Math.log2(n + 1)) + 1);
  /** 2 つの値の表。p0 は 0 が出る割合(65536 分のいくつか)。 */
  const bitTable = () => ({ bit: true, p0: 32768, n: 0 });
  /** 16 種類までの表。c は累積値。 */
  const symbolTable = (kinds = 16) => ({ c: Array.from({ length: 15 }, (_, i) => (i + 1 >= kinds ? 32768 : Math.floor((i + 1) * 32768 / kinds))), n: 0 });
  /** 実際に使う境目。どの値にも、少しだけ幅を残す。 */
  const bounds = (t) => t.c.map((c, i) => c - (c >> 9) + 4 * (i + 1));
  /** 表が予想する割合。 */
  function chances(t, kinds = 16) {
    if (t.bit) return [t.p0 / 65536, 1 - t.p0 / 65536];
    const f = [0, ...bounds(t), 32768];
    return Array.from({ length: kinds }, (_, i) => (f[i + 1] - f[i]) / 32768);
  }
  function learn(t, value) {
    const r = rate(t.n);
    if (t.bit) t.p0 += value === 0 ? (65535 - t.p0) >> r : -(t.p0 >> r);
    else t.c = t.c.map((c, i) => (i >= value ? c + ((32768 - c) >> r) : c - (c >> r)));
    if (t.n < 31) t.n++;
  }
  const copy = (t) => (t.bit ? { ...t } : { c: t.c.slice(), n: t.n });

  /** 終わりに書くバイト数(6.3 節)。 */
  const tailBytes = (range) => Math.floor((64 - (range.toString(2).length - 2) + 7) / 8);

  // ---- 書く側と読む側(6 章) ----
  /** 両方に共通の部分。onStep に、1 回ごとの区間と費用を渡す。 */
  class Coder {
    constructor(onStep) { this.range = MASK; this.onStep = onStep; this.bits = 0; }
    /** 予想表で 2 つの値を書く。 */
    bit(value, t) {
      const bound = (this.range >> 16n) * BigInt(t.p0);
      const v = this.decoding ? (this.code < bound ? 0 : 1) : value;
      this.step("bit", v, v === 0 ? 0n : bound, v === 0 ? bound : this.range - bound, t);
      learn(t, v);
      return v;
    }
    /** 予想表で 16 種類までの値を書く。 */
    symbol(value, t) {
      const f = bounds(t), r = this.range >> 15n;
      let v = value;
      if (this.decoding) {
        const q = this.code / r;
        v = f.filter((x) => BigInt(x) <= (q > 32767n ? 32767n : q)).length;
      }
      const lo = v === 0 ? 0n : r * BigInt(f[v - 1]), hi = v === 15 ? this.range : r * BigInt(f[v]);
      this.step("symbol", v, lo, hi - lo, t);
      learn(t, v);
      return v;
    }
    /** 予想せずに、そのまま書く。bits は 32 まで。 */
    raw(value, bits) {
      if (bits > 16) { const high = this.raw(value >>> 16, bits - 16); return high * 65536 + this.raw(value & 65535, 16); }
      if (bits === 0) return 0;
      const r = this.range >> BigInt(bits), last = (1n << BigInt(bits)) - 1n;
      let v = BigInt(value);
      if (this.decoding) { v = this.code / r; if (v > last) v = last; }
      this.step("raw", Number(v), r * v, r, null);
      return Number(v);
    }
    step(kind, value, offset, width, table) {
      const cost = -Math.log2(Number(width) / Number(this.range));
      this.bits += cost;
      if (this.onStep) this.onStep({ kind, value, offset, width, before: this.range, cost, table: table && copy(table) });
      this.narrow(offset, width);
    }
  }

  class Encoder extends Coder {
    constructor(onStep) { super(onStep); this.low = 0n; this.carry = 0n; this.cache = 0n; this.pending = 0; this.bytes = []; }
    get decoding() { return false; }
    narrow(offset, width) {
      const low = this.low + offset;
      if (low > MASK) this.carry = 1n;
      this.low = low & MASK;
      this.range = width;
      if (width < TOP) this.shift();
    }
    shift() {
      const top = this.low >> 32n;
      if (this.pending === 0 || top !== WORD || this.carry !== 0n) { this.flush(); this.cache = top; this.pending = 1; } else this.pending++;
      this.low = (this.low << 32n) & MASK;
      this.range <<= 32n;
      this.carry = 0n;
    }
    flush() {
      if (this.pending === 0) return;
      this.word(this.cache + this.carry);
      while (--this.pending > 0) this.word(WORD + this.carry);
    }
    word(w) { w &= WORD; for (const s of [24n, 16n, 8n, 0n]) this.bytes.push(Number(w >> s & 255n)); }
    finish() {
      const k = tailBytes(this.range), below = MASK >> BigInt(8 * k);
      let v = this.low + below;
      if (v > MASK) { this.carry = 1n; v &= MASK; }
      v &= ~below & MASK;
      this.flush();
      for (let i = 0; i < k; i++) this.bytes.push(Number(v >> BigInt(56 - 8 * i) & 255n));
      return Uint8Array.from(this.bytes);
    }
  }

  class Decoder extends Coder {
    constructor(bytes, onStep) { super(onStep); this.source = bytes; this.at = 0; this.shifts = 0; this.code = this.word() << 32n; this.code |= this.word(); }
    get decoding() { return true; }
    word() {
      let w = 0n;
      for (let i = 0; i < 4; i++, this.at++) {
        if (this.at >= this.source.length + 7) throw new Error("データが途中で終わっています。");
        w = w << 8n | BigInt(this.source[this.at] ?? 0);
      }
      return w;
    }
    narrow(offset, width) {
      this.code -= offset;
      this.range = width;
      if (width < TOP) { this.code = this.code << 32n | this.word(); this.range = width << 32n; this.shifts++; }
    }
    finish() {
      const used = this.shifts * 4 + tailBytes(this.range);
      if (used > this.source.length) throw new Error("データが途中で終わっています。");
      return used;
    }
  }

  // ---- 値の書き方(5 章) ----
  /** 表をまとめて持つモデル。reset で学習前に戻る。 */
  class Model {
    constructor() { this.tables = []; this.start = null; this.resets = []; }
    /** count 個の表を用意する。初めて使うときに作る。 */
    declare(count, make) {
      const first = this.tables.length;
      for (let i = 0; i < count; i++) this.tables.push({ make, now: null });
      return (i) => { const t = this.tables[first + i]; t.id = first + i; return t.now ??= this.start?.has(first + i) ? copy(this.start.get(first + i)) : t.make(); };
    }
    reset() { for (const t of this.tables) t.now = null; for (const r of this.resets) r(); }

    flag(contexts = 1) {
      const t = this.declare(contexts, bitTable);
      return { code: (c, v, context = 0) => c.bit(v ? 1 : 0, t(context)) === 1 };
    }
    /** 種類が決まっている値。 */
    symbols(kinds, contexts = 1) {
      const check = (c, v, context) => {
        if (!(context >= 0 && context < contexts)) throw new Error(`ヒントの番号 ${context} が範囲外です。`);
        if (!c.decoding && !(v >= 0 && v < kinds)) throw new Error(`値 ${v} が範囲外です。`);
      };
      const done = (v) => { if (v >= kinds) throw new Error("使わない番号が出てきました。データが壊れています。"); return v; };
      if (kinds <= 16) {
        const t = this.declare(contexts, () => symbolTable(kinds));
        return { code: (c, v, context = 0) => { check(c, v, context); return done(c.symbol(v, t(context))); }, table: t };
      }
      const high = this.declare(contexts, () => symbolTable(Math.ceil(kinds / 16))), low = this.declare(contexts * 16, () => symbolTable(16));
      return { code: (c, v, context = 0) => { check(c, v, context); const h = c.symbol(v >> 4, high(context)); return done(h * 16 + c.symbol(v & 15, low(context * 16 + h))); } };
    }
    /** 整数。けた数、上位の 4 ビット、残りの順に書く。安全に扱える 2^53 まで。 */
    integer(contexts = 1) {
      const length = this.declare(contexts * 5, () => symbolTable(16));
      const lead = [];
      for (let d = 0; d <= 64; d++) lead.push(this.declare(1, () => symbolTable(1 << Math.max(0, Math.min(4, d - 1)))));
      const code = (c, value, context = 0) => {
        const v = BigInt(value), digits = v === 0n ? 0 : v.toString(2).length;
        let len = 0;
        for (let step = 0; step < 5; step++) {
          const part = c.symbol(Math.min(digits - len, 15), length(context * 5 + step));
          len += part;
          if (part < 15) break;
        }
        if (len <= 1) return len;
        if (len > 64) throw new Error("整数のけた数が範囲外です。データが壊れています。");
        let rest = len - 1;
        const head = Math.min(rest, 4);
        rest -= head;
        const top = c.symbol(Number(v >> BigInt(rest) & (1n << BigInt(head)) - 1n), lead[len](0));
        if (top >> head) throw new Error("整数の上位のけたが範囲外です。データが壊れています。");
        let result = 1n << BigInt(head) | BigInt(top);
        while (rest > 0) {
          const bits = Math.min(rest, 16);
          rest -= bits;
          result = result << BigInt(bits) | BigInt(c.raw(Number(v >> BigInt(rest) & (1n << BigInt(bits)) - 1n), bits));
        }
        return Number(result);
      };
      return {
        code,
        /** 負にもなる値。0、−1、1、−2、2 … の順に、0、1、2、3、4 … と番号を付ける。 */
        codeSigned: (c, value, context = 0) => { const z = BigInt(code(c, value >= 0 ? BigInt(value) * 2n : BigInt(value) * -2n - 1n, context)); return Number(z >> 1n ^ -(z & 1n)); }
      };
    }
    /** 文字列。前に出た物は番号で、初めての物は 1 バイトずつ書く。 */
    text(contexts = 1, repeats = false) {
      const kind = this.symbols(4, contexts), back = this.integer(contexts), length = this.integer();
      const high = this.declare(256, () => symbolTable(16)), low = this.declare(4096, () => symbolTable(16));
      const hit = repeats ? this.flag(32) : null;
      let words = [], numbers = new Map(), past = [0], places = new Map();
      this.resets.push(() => { words = []; numbers = new Map(); past = [0]; places = new Map(); });
      const utf8 = new TextEncoder(), text = new TextDecoder("utf-8", { fatal: true });
      const byte = (c, v, previous) => { const h = c.symbol(v >> 4, high(previous)); return h * 16 + c.symbol(v & 15, low(previous * 16 + h)); };
      return {
        code: (c, value, context = 0) => {
          const known = c.decoding ? undefined : numbers.get(value);
          const k = kind.code(c, known === undefined ? 1 : 0, context);
          if (k === 0) {
            const b = back.code(c, c.decoding ? 0 : words.length - 1 - known, context);
            if (b >= words.length) throw new Error("文字列の番号が範囲外です。データが壊れています。");
            return words[words.length - 1 - b];
          }
          if (k !== 1) throw new Error("文字列の種類が違います。データが壊れています。");
          const source = c.decoding ? null : utf8.encode(value), size = length.code(c, source ? source.length : 0);
          if (size > 100000) throw new Error("文字列が長すぎます。データが壊れています。");
          const out = new Uint8Array(size);
          let previous = 0, guessAt = 0, run = 0, hash = 0;
          for (let i = 0; i < size; i++) {
            let b = source ? source[i] : 0, found = false;
            if (repeats) {
              const place = Math.imul(hash, 2654435761) >>> 16;
              if (guessAt === 0) { guessAt = places.get(place) ?? 0; run = 0; }
              places.set(place, past.length);
              if (guessAt !== 0) {
                const guess = past[guessAt];
                found = hit.code(c, b === guess, Math.min(run, 31));
                if (found) { b = guess; guessAt++; run++; } else { guessAt = 0; run = 0; }
              }
            }
            if (!found) b = byte(c, b, previous);
            out[i] = previous = b;
            if (repeats) { past.push(b); hash = (hash << 8 | b) >>> 0; }
          }
          let result = value;
          if (!source) {
            try { result = text.decode(out); } catch { throw new Error("文字として読めないバイトが出てきました。データが壊れています。"); }
            if (numbers.has(result)) throw new Error("登録済みの文字列が、もう一度書かれています。データが壊れています。");
          }
          numbers.set(result, words.length);
          words.push(result);
          return result;
        }
      };
    }
    /** 次の 1 件へ持ち越す値。 */
    keep(initial) { const k = { value: initial }; this.resets.push(() => { k.value = initial; }); return k; }
    keepMap() { const m = new Map(); this.resets.push(() => m.clear()); return m; }
  }

  /** 一覧を書く。件数の後に、1 件ずつ書く。code(c, item) は、書いた値(読むときは読んだ値)を返す関数。 */
  class List {
    constructor(item) { this.model = new Model(); this.count = this.model.integer(); this.item = item; }
    reset() { this.model.reset(); this.item.reset(); }
    run(c, items, blank, limit = 100000) {
      this.reset();
      const n = this.count.code(c, items ? items.length : 0), out = [];
      if (n > limit) throw new Error("件数が多すぎます。データが壊れています。");
      for (let i = 0; i < n; i++) out.push(this.item.code(c, items ? items[i] : blank));
      return out;
    }
    encode(items, onStep) { const c = new Encoder(onStep); this.run(c, items); return c.finish(); }
    decode(bytes, blank, onStep) { const c = new Decoder(bytes, onStep), out = this.run(c, null, blank); c.finish(); return out; }
    /** 見本で練習させる(7.3 節)。文字列の表は使わないモデルだけ。 */
    train(messages, confidence = 3) {
      const models = [this.model, this.item.model];
      for (const m of models) m.start = null;
      const counts = models.map(() => new Map());
      for (const message of messages) {
        const c = new Encoder(), learnOne = (t, v) => models.forEach((m, k) => {
          const id = m.tables.findIndex((x) => x.now === t);
          if (id < 0) return;
          const at = counts[k].get(id) ?? counts[k].set(id, Array(16).fill(0)).get(id);
          at[v]++;
        });
        for (const name of ["bit", "symbol"]) { const plain = Coder.prototype[name]; c[name] = function (v, t) { learnOne(t, v); return plain.call(this, v, t); }; }
        this.run(c, message);
      }
      models.forEach((m, k) => {
        m.start = new Map();
        for (const [id, seen] of counts[k]) {
          const t = m.tables[id].make(), total = seen.reduce((a, b) => a + b, 0), half = Math.floor((total + 2) / 2);
          if (t.bit) t.p0 = Math.max(64, Math.min(65472, Math.floor((seen[0] * 65536 + 2 * t.p0 + half) / (total + 2))));
          else { let sum = 0; t.c = t.c.map((c, i) => { sum += seen[i]; return Math.floor((sum * 32768 + 2 * c + half) / (total + 2)); }); }
          t.n = confidence;
          m.start.set(id, t);
        }
      });
      this.reset();
    }
  }

  /** .NET の new Random(seed) と同じ順に数を出す。見本の C# と同じデータを作るため。 */
  class NetRandom {
    constructor(seed) {
      const big = 2147483647, a = Array(56).fill(0);
      let mj = 161803398 - Math.abs(seed), mk = 1, at = 0;
      a[55] = mj;
      for (let i = 1; i < 55; i++) { if ((at += 21) >= 55) at -= 55; a[at] = mk; mk = mj - mk; if (mk < 0) mk += big; mj = a[at]; }
      for (let k = 1; k < 5; k++) for (let i = 1; i < 56; i++) { let n = i + 30; if (n >= 55) n -= 55; a[i] = (a[i] - a[1 + n]) | 0; if (a[i] < 0) a[i] += big; }
      this.a = a; this.i = 0; this.j = 21;
    }
    sample() {
      if (++this.i >= 56) this.i = 1;
      if (++this.j >= 56) this.j = 1;
      let v = this.a[this.i] - this.a[this.j];
      if (v === 2147483647) v--;
      if (v < 0) v += 2147483647;
      this.a[this.i] = v;
      return v * (1 / 2147483647);
    }
    next(min, max) { if (max === undefined) { max = min; min = 0; } return Math.floor(this.sample() * (max - min)) + min; }
  }

  return { Encoder, Decoder, Model, List, NetRandom, bitTable, symbolTable, bounds, chances, learn, copy, rate };
})();
