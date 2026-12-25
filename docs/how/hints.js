// 「ヒントの選び方」の図の動き。
(() => {
  "use strict";
  const { part, num, el, choices } = window.GuideKit;
  const { bars, hidden, verdict, quiz, chart } = window.LessonKit;
  const { Encoder, Decoder, Model, List, NetRandom, symbolTable, bounds, learn } = window.ContextCodec;
  const { countries, currencies } = window.Sales;
  const figure = (id) => document.getElementById(id);
  const bytesOf = (bits) => `${num(Math.ceil(bits / 8))} バイト`;

  // 1. ヒントを選ぶ。1 件は国、通貨、商品の順に書く。
  {
    const fig = figure("fig-pick"), items = ["りんご", "バナナ", "さくらんぼ", "ぶどう", "メロン"], sales = window.Sales.make(1000).map((s) => ({ ...s, item: items.indexOf(s.item) }));
    const targets = [["国", countries, "country", 0], ["通貨", currencies, "currency", 1], ["商品", items, "item", 2]];
    // 最後の数は、1 件の中で何番目に書くか。前の売上の値なら −1。
    const hints = [
      ["なし", ["いつも"], () => 0, -1], ["同じ売上の国", countries, (s) => s.country, 0], ["同じ売上の商品", items, (s) => s.item, 2],
      ["前の売上の国", [...countries, "前がない"], (s, i) => (i ? sales[i - 1].country : 3), -1], ["番号の最後の数字", Array.from({ length: 10 }, (_, i) => String(i)), (s) => s.id % 10, -1]
    ];
    let target = 1, hint = 1;
    const cost = (t, h) => { const c = new Encoder(), tables = h[1].map(() => symbolTable(t[1].length)); sales.forEach((s, i) => c.symbol(s[t[2]], tables[h[2](s, i)])); return c.bits; };
    const render = () => {
      const t = targets[target], h = hints[hint], plain = cost(t, hints[0]), usable = h[3] < t[3];
      const counts = h[1].map(() => t[1].map(() => 0));
      sales.forEach((s, i) => { counts[h[2](s, i)][s[t[2]]]++; });
      const seen = h[1].map((name, i) => [name, counts[i]]).filter(([, c]) => c.some(Boolean));
      part(fig, "table").replaceChildren(el("thead", {}, el("tr", {}, el("th", { scope: "col" }, h[0]), ...t[1].map((n) => el("th", { scope: "col" }, n)))),
        el("tbody", {}, ...seen.map(([name, c]) => { const top = Math.max(...c); return el("tr", {}, el("th", { scope: "row" }, name), ...c.map((v) => { const td = el("td", {}, num(v)); td.style.background = `color-mix(in srgb, var(--value) ${Math.round(100 * v / top)}%, transparent)`; return td; })); })));
      const bits = cost(t, h), gain = plain - bits;
      if (!usable) verdict(fig, false, "使えません", h[3] === t[3] ? "予想する値そのものです。読む側は、まだ知りません。" : `${h[0].replace("同じ売上の", "")}は、${t[0]}より後に書きます。読む側は、まだ知りません。`);
      else if (hint === 0) verdict(fig, true, "ヒントなし", "いつも同じ、1 つの表で予想します。");
      else if (gain > 40) verdict(fig, true, "よいヒントです", "どの行も、1 か所に集まっています。その場合の値を、よく言い当てます。");
      else verdict(fig, false, "役に立ちません", "どの行も、同じように散らばっています。表が分かれた分だけ、覚えるのが遅くなりました。");
      bars(part(fig, "bars"), [["ヒントなし", plain, bytesOf(plain), hint === 0], ...(hint === 0 ? [] : [[h[0], usable ? bits : 0, usable ? bytesOf(bits) : "使えない", true]])], Math.max(plain, bits));
    };
    choices(part(fig, "target"), targets.map((t) => t[0]), (i) => { target = i; render(); }, 1);
    choices(part(fig, "hint"), hints.map((h) => h[0]), (i) => { hint = i; render(); }, 1);
  }

  // 2. 増やしすぎの損
  {
    const fig = figure("fig-many"), range = part(fig, "range"), sizes = [100, 1000, 10000], cache = new Map();
    let count = 1;
    /** 書くと何ビットになるかだけを求める。区間の計算はせず、表の割合から足す。 */
    const cost = (values, hint, kinds) => {
      const tables = new Map();
      let bits = 0;
      values.forEach((v, i) => {
        const h = hint ? hint[i] : 0, t = tables.get(h) ?? tables.set(h, symbolTable(kinds)).get(h), f = bounds(t);
        bits -= Math.log2(((v === 15 ? 32768 : f[v]) - (v ? f[v - 1] : 0)) / 32768);
        learn(t, v);
      });
      return bits;
    };
    const results = (n) => {
      if (cache.has(n)) return cache.get(n);
      const r = new NetRandom(3), parent = Array.from({ length: n }, () => r.next(4)), values = parent.map((p) => (r.sample() < 0.8 ? p : r.next(5)));
      const noise = Array.from({ length: n }, () => r.next(1024));
      const out = { good: cost(values, parent, 5) / n, plain: cost(values, null, 5) / n, bad: Array.from({ length: 11 }, (_, k) => cost(values, noise.map((x) => x % 2 ** k), 5) / n) };
      cache.set(n, out);
      return out;
    };
    const render = () => {
      const n = sizes[count], k = Number(range.value), r = results(n), max = Math.max(...r.bad, 2.4);
      const one = (v) => `1 件 ${v.toFixed(2)} ビット`;
      part(fig, "value").textContent = `${num(2 ** k)} 種類`;
      chart(part(fig, "stage"), "ヒントの種類が増えるほど、1 件が長くなる", [[r.bad, "l-accent"], [r.bad.map(() => r.plain), "l-ink needle"]],
        { min: 0.8, max: max + 0.1, ticks: [[1, "1"], [1.5, "1.5"], [2, "2"]], title: "1 件の長さ(ビット)", left: "1 種類", right: "1,024 種類" }, [[k, r.bad[k], r.bad[k].toFixed(2)]]);
      bars(part(fig, "bars"), [["ヒントなし", r.plain, one(r.plain), false], ["本当に関係のあるヒント(4 種類)", r.good, one(r.good), false], [`関係のないヒント(${num(2 ** k)} 種類)`, r.bad[k], one(r.bad[k]), true]]);
      part(fig, "detail").textContent = k === 0 ? "1 種類なら表は 1 つなので、ヒントなしと同じです。" : `1 つの表に来るのは、平均 ${(n / 2 ** k).toLocaleString("ja-JP", { maximumFractionDigits: 1 })} 件です。`;
    };
    choices(part(fig, "count"), sizes.map((n) => `${num(n)} 件`), (i) => { count = i; render(); }, 1);
    range.addEventListener("input", render);
  }

  // 3. 読む側にも分かるヒントか
  {
    const fig = figure("fig-mistake"), sales = window.Sales.make(60, 7), shown = 8;
    const run = (mistake) => {
      const list = new List(new window.Sales.SaleModel({ ...window.Sales.all, mistake })), bytes = list.encode(sales);
      // 例外になっても、そこまでに読めた分を見せる。
      const back = [], c = new Decoder(bytes);
      list.reset();
      try { for (let n = list.count.code(c, 0); back.length < n;) back.push(list.item.code(c, window.Sales.blank)); c.finish(); return { back }; } catch (e) { return { error: e.message, back }; }
    };
    const ways = [
      ["読んだ値を使う", "country  = _country.Code(ref c, v.Country, …);\ncurrency = _currency.Code(ref c, v.Currency, context: country);"],
      ["元の値を使う(間違い)", "country  = _country.Code(ref c, v.Country, …);\ncurrency = _currency.Code(ref c, v.Currency, context: v.Country);"]
    ];
    choices(part(fig, "choices"), ways.map((w) => w[0]), (i) => {
      const { back, error } = run(i === 1), wrong = sales.filter((s, k) => back[k] && JSON.stringify(s) !== JSON.stringify(back[k])).length;
      const first = Math.max(0, sales.findIndex((s, k) => JSON.stringify(s) !== JSON.stringify(back[k]))), from = i === 1 ? Math.max(0, first - 2) : 0;
      const cell = (a, b, text) => (b === undefined ? el("td", { class: "is-bad" }, "読めない") : a === b ? el("td", {}, text(b)) : el("td", { class: "is-bad" }, `${text(b)} ✕`));
      part(fig, "code").textContent = ways[i][1];
      part(fig, "table").replaceChildren(el("thead", {}, el("tr", {}, ...["件", "書いた国", "書いた通貨", "読んだ国", "読んだ通貨"].map((x) => el("th", { scope: "col" }, x)))),
        el("tbody", {}, ...sales.slice(from, from + shown).map((s, k) => el("tr", {}, el("td", {}, String(from + k + 1)), el("td", {}, countries[s.country]), el("td", {}, currencies[s.currency]),
          cell(s.country, back[from + k]?.country, (v) => countries[v]), cell(s.currency, back[from + k]?.currency, (v) => currencies[v])))));
      if (i === 0) verdict(fig, true, "60 件とも、元に戻りました", "書く側も読む側も、同じ国を見て表を選びました。");
      else verdict(fig, false, error ? "途中で読めなくなりました" : `例外にならず、${wrong} 件が違う値になりました`, `読む側の v.Country は、まだ空(日本)です。違う表を使った ${first + 1} 件目から、ずれ始めました。${error ? `(${error})` : ""}`);
    });
  }

  // 4. 温度の書き方
  {
    const fig = figure("fig-quiz"), data = window.Sales.makeReadings(1000, 1);
    const size = (run) => { const m = new Model(), n = m.integer(10), last = new Map(), c = new Encoder(); for (const r of data) run(c, n, r, last); return c.finish().length; };
    const items = [
      ["温度を、そのまま書く", size((c, n, r) => n.code(c, r.temperature, 0)), false, "ほとんど縮みません", "10 台の温度が混ざるので、次の温度を言い当てられません。"],
      ["温度計の番号をヒントにする", size((c, n, r) => n.code(c, r.temperature, r.sensor)), false, "かえって大きくなりました", "温度計ごとに表を分けても、けた数はほとんど同じです。表が分かれて、覚えるのが遅くなった分だけ損をしました。"],
      ["同じ温度計の、前回との差を書く", size((c, n, r, last) => { n.codeSigned(c, r.temperature - (last.get(r.sensor) ?? 0), 0); last.set(r.sensor, r.temperature); }), true, "そのとおりです", "差は、ほとんどが −1、0、1 です。小さくて、しかも予想できます。"]
    ];
    quiz(part(fig, "choices"), items.map((x) => x[0]), (i) => {
      if (i >= 0) verdict(fig, ...items[i].slice(2));
      hidden(part(fig, "bars"), i < 0, items.map((x, j) => [x[0], x[1], `${num(x[1])} バイト`, i === j]));
    });
  }
})();
