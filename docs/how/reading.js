// 「読む側と、壊れたデータ」の図の動き。
(() => {
  "use strict";
  const { part, num, el, choices, stepper } = window.GuideKit;
  const { bars, hidden, verdict, quiz, strip } = window.LessonKit;
  const { Encoder, Decoder, List, symbolTable, chances, bounds, copy } = window.ContextCodec;
  const { countries, currencies } = window.Sales;
  const figure = (id) => document.getElementById(id);
  const percent = (p) => `${Math.round(100 * p)}%`;

  // 1. 書く側と読む側
  {
    const fig = figure("fig-mirror"), data = [0, 0, 1, 1, 1, 0, 2, 2, 2, 2, 0, 0], write = symbolTable(3), read = symbolTable(3), enc = new Encoder(), steps = [];
    const writers = data.map((v) => { const before = copy(write); enc.symbol(v, write); return before; });
    const dec = new Decoder(enc.finish());
    data.forEach((_, i) => {
      const before = copy(read), f = [0, ...bounds(before).slice(0, 2), 32768], at = Number(dec.code * 100000n / dec.range) / 100000;
      const v = dec.symbol(0, read);
      steps.push({ v, at, writer: writers[i], reader: before, shares: [0, 1, 2].map((k) => (f[k + 1] - f[k]) / 32768) });
    });
    const show = (host, t) => bars(host, chances(t, 3).map((p, i) => [countries[i], p, percent(p), true]), 1);
    stepper(fig, steps.length, (i) => {
      const s = steps[i];
      show(part(fig, "writer"), s.writer);
      show(part(fig, "reader"), s.reader);
      strip(part(fig, "stage"), `点線は${countries[s.v]}の部分にある`, countries, s.shares, { on: s.v, needle: s.at });
      part(fig, "history").replaceChildren(...steps.slice(0, i + 1).map((x) => el("span", {}, countries[x.v])));
      part(fig, "detail").textContent = `${i + 1} 件目は「${countries[s.v]}」と読めました。この後、両方の表を同じように直します。`;
    });
  }

  // 2. 壊してみる
  const TABLE = Array.from({ length: 256 }, (_, i) => { for (let k = 0; k < 8; k++) i = i & 1 ? (i >>> 1) ^ 0x82F63B78 : i >>> 1; return i >>> 0; });
  const crc32c = (bytes) => { let c = 0; for (const b of bytes) c = TABLE[(c ^ b) & 255] ^ (c >>> 8); return c >>> 0; };
  {
    const fig = figure("fig-break"), place = part(fig, "place"), crc = part(fig, "crc"), sales = window.Sales.make(10, 7), list = new List(new window.Sales.SaleModel(window.Sales.all)), body = list.encode(sales);
    const same = (a, b) => JSON.stringify(a) === JSON.stringify(b);
    const check = crc32c(body), tail = [24, 16, 8, 0].map((s) => check >>> s & 255);
    const read = (bytes, checked) => {
      if (checked && (bytes.length !== body.length || crc32c(bytes) !== check)) return { error: "検査値が合いません。", early: true };
      try { return { back: list.decode(bytes, window.Sales.blank) }; } catch (e) { return { error: e.message }; }
    };
    const ways = [["1 ビットを変える", (p) => { const b = body.slice(); b[p >> 3] ^= 128 >> (p & 7); return b; }, body.length * 8], ["途中で切る", (p) => body.slice(0, p), body.length]];
    let way = 0;
    /** すべての場所を壊し、例外になった数と、違う値が読めた数を数える。 */
    const totals = ways.map(([, make, count]) => { let stopped = 0, wrong = 0; for (let p = 0; p < count; p++) { const r = read(make(p)); if (r.error) stopped++; else if (!same(r.back, sales)) wrong++; } return { count, stopped, wrong, same: count - stopped - wrong }; });
    const render = () => {
      const [, make, count] = ways[way], p = Number(place.value), bytes = make(p), r = read(bytes, crc.checked), hit = way === 0 ? p >> 3 : p;
      part(fig, "value").textContent = way === 0 ? `${hit + 1} バイト目` : `${p} バイト`;
      const box = (b, i, kind) => el("span", { class: `byte ${kind}${way === 1 && i >= p ? " is-gone" : ""}${way === 0 && i === hit ? " is-hit" : ""}` }, b.toString(16).toUpperCase().padStart(2, "0"));
      part(fig, "bytes").replaceChildren(...Array.from(body, (b, i) => box(way === 0 ? bytes[i] : b, i, "k-value")), ...(crc.checked ? tail.map((b, i) => box(b, body.length + i, "k-mark")) : []));
      const wrong = r.back ? sales.filter((s, i) => !same(s, r.back[i])).length : 0;
      if (r.error) verdict(fig, true, r.early ? "読み始める前に、気づけました" : "途中で、例外になりました", r.error); else if (same(r.back, sales)) verdict(fig, true, "元と同じ値が読めました", "この部分は、たまたま結果に響きませんでした。");
      else verdict(fig, false, "例外にならず、違う値が読めました", `10 件のうち ${wrong} 件${r.back.length === 10 ? "" : `(件数は ${num(r.back.length)} 件になりました)`}が違います。気づかずに使ってしまいます。`);
      const cell = (a, b, text) => (!r.back ? el("td", {}, "—") : b === undefined ? el("td", { class: "is-bad" }, "ない") : el("td", a === b ? {} : { class: "is-bad" }, `${text(b)}${a === b ? "" : " ✕"}`));
      part(fig, "table").replaceChildren(el("thead", {}, el("tr", {}, ...["書いた売上", "読んだ番号", "国", "通貨", "商品", "価格"].map((x) => el("th", { scope: "col" }, x)))),
        el("tbody", {}, ...sales.map((s, i) => { const b = r.back?.[i]; return el("tr", {}, el("td", {}, `${s.id} ${s.item}`), cell(s.id, b?.id, String), cell(s.country, b?.country, (v) => countries[v]), cell(s.currency, b?.currency, (v) => currencies[v]), cell(s.item, b?.item, String), cell(s.price, b?.price, num)); })));
      const t = totals[way], stopped = crc.checked ? count : t.stopped, rows = [["例外になり、気づける", stopped, true], ["違う値が読めて、気づけない", crc.checked ? 0 : t.wrong, false], ["元と同じ値が読める", crc.checked ? 0 : t.same, false]];
      bars(part(fig, "bars"), rows.map(([name, n, main]) => [name, n, `${num(n)} / ${num(count)} 通り`, main]), count);
    };
    choices(part(fig, "how"), ways.map((w) => w[0]), (i) => { way = i; place.max = ways[i][2] - 1; place.value = Math.floor(ways[i][2] * 0.6); render(); });
    place.addEventListener("input", render);
    crc.addEventListener("change", render);
  }

  // 3. 上限
  {
    const fig = figure("fig-limit"), count = part(fig, "count"), limit = part(fig, "limit"), cache = new Map();
    const text = (n) => (n >= 1048576 ? `${num(Math.round(n / 1048576))} MiB` : n >= 1024 ? `${num(Math.round(n / 1024))} KiB` : `${num(n)} バイト`);
    /** 同じ売上を n 件並べたときの大きさ。10,000 件より先は、増え方が一定なので延長する。 */
    const size = (n) => {
      if (n > 10000) return size(10000) + Math.round((size(10000) - size(5000)) / 5000 * (n - 10000));
      if (!cache.has(n)) cache.set(n, window.Sales.measure(Array(n).fill(window.Sales.make(1)[0]), window.Sales.all).bytes.length);
      return cache.get(n);
    };
    const render = () => {
      const n = 10 ** (Number(count.value) + 2), max = 2 ** Number(limit.value) * 1048576, need = n * 40, small = size(n);
      part(fig, "value").textContent = `${num(n)} 件`;
      part(fig, "limit-value").textContent = text(max);
      bars(part(fig, "bars"), [["届いたデータ", small, text(small), true], ["元に戻すのに要るメモリ", need, text(need), false]]);
      if (need > max) verdict(fig, true, "メモリを取る前に、止めました", `${text(need)} は、上限の ${text(max)} を超えます。例外にして、読むのをやめます。`); else verdict(fig, true, "上限の中なので、読みます", `届いたデータの約 ${num(Math.round(need / small))} 倍にふくらみます。`);
    };
    for (const r of [count, limit]) r.addEventListener("input", render);
    render();
  }

  // 4. 気づけない割合(仕様書 11 章の測定結果)
  {
    const fig = figure("fig-quiz"), items = [["約 1%", false], ["約 10%", false], ["約 50%", true]];
    quiz(part(fig, "choices"), items.map((x) => x[0]), (i) => {
      if (i >= 0) verdict(fig, items[i][1], items[i][1] ? "そのとおりです" : "もっと多くなります", "件数が少ないと、ずれが広がる前に終わります。おかしな値が出てくる機会がなく、例外になりません。");
      hidden(part(fig, "bars"), i < 0, [["200 件", 1.3], ["10 件", 3.1], ["3 件", 7.6], ["1 件", 50.1]].map(([name, v]) => [`売上 ${name}`, v, `${v}%`, name === "1 件"]));
    });
  }
})();
