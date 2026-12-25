// 「どうして小さくなるのか」の図の動き。
(() => {
  "use strict";
  const { part, num, el, walk } = window.GuideKit;
  const { WIDE, svg, bars, hidden, verdict, quiz } = window.LessonKit;
  const { Encoder, symbolTable, bitTable, chances, NetRandom } = window.ContextCodec;
  const { countries, currencies } = window.Sales;
  const figure = (id) => document.getElementById(id);
  const one = (x) => x.toLocaleString("ja-JP", { minimumFractionDigits: 1, maximumFractionDigits: 1 });
  /** 小さい値は、0 と見間違えないように細かく出す。 */
  const bitText = (x) => `${x < 1 ? x.toFixed(2) : one(x)} ビット`;

  // 1. 予想のゲーム。前の国をヒントにした予想表を、そのまま使う。
  {
    const fig = figure("fig-guess"), total = 40, answers = window.Sales.make(total, 7).map((s) => s.country);
    let at, hits, tables, coder, seen;
    const table = () => tables[at === 0 ? 3 : answers[at - 1]];
    const rows = countries.map((name, i) => {
      const bar = el("div", { class: "bar" }), text = el("span", {}), button = el("button", { type: "button", onclick: () => answer(i) }, name);
      part(fig, "answers").append(button);
      part(fig, "rows").append(el("div", { class: "guess-row" }, el("b", {}, name), el("div", { class: "bar-track" }, bar), text));
      return { bar, text, button };
    });
    function show(message) {
      const p = at < total ? chances(table(), 3) : null;
      rows.forEach((r, i) => {
        r.button.disabled = !p;
        r.bar.style.width = p ? `${100 * p[i]}%` : "0";
        r.text.textContent = p ? `${Math.round(100 * p[i])}% → ${bitText(-Math.log2(p[i]))}` : "おわり";
      });
      part(fig, "auto").disabled = !p;
      part(fig, "detail").textContent = message;
      part(fig, "history").replaceChildren(...seen.map((s) => el("span", s.hit ? {} : { class: "is-miss" }, countries[s.value])));
      bars(part(fig, "bars"), [["予想せずに書く(1 件に 2 ビット)", at * 2, `${at * 2} ビット`, false], ["ContextEncDec", coder.bits, `${one(coder.bits)} ビット`, true]], Math.max(at * 2, coder.bits, 1));
    }
    function step() {
      const value = answers[at], p = chances(table(), 3), before = coder.bits;
      coder.symbol(value, table());
      seen.push({ value, hit: p[value] === Math.max(...p) });
      at++;
      return coder.bits - before;
    }
    function answer(i) {
      const value = answers[at], cost = step();
      if (i === value) hits++;
      show(`${i === value ? "当たり!" : "残念。"}答えは${countries[value]}でした。これを書くのに ${bitText(cost)} かかりました。(あなたの当たり: ${at} 件中 ${hits} 件)`);
      if (at < total) return;
      part(fig, "again").focus();
    }
    function reset() {
      at = 0; hits = 0; seen = []; coder = new Encoder(); tables = Array.from({ length: 4 }, () => symbolTable(3));
      show("まだ 1 件も見ていないので、どの国も同じ出やすさです。");
    }
    part(fig, "auto").addEventListener("click", () => {
      while (at < total) step();
      show(`${total} 件を書き終えました。予想せずに書くと ${total * 2} ビット、予想すると ${one(coder.bits)} ビットです。`);
    });
    part(fig, "again").addEventListener("click", reset);
    reset();
  }

  // 2. 割合と長さ
  {
    const fig = figure("fig-length"), range = part(fig, "range"), W = WIDE, H = 230;
    const x = (p) => 60 + p * (W - 80), y = (b) => 190 - b * 24;
    const curve = Array.from({ length: 99 }, (_, i) => `${i ? "L" : "M"}${x((i + 1) / 100)} ${y(-Math.log2((i + 1) / 100))}`).join("");
    const render = () => {
      const p = range.value / 100, yes = -Math.log2(p), no = -Math.log2(1 - p), mean = p * yes + (1 - p) * no;
      part(fig, "value").textContent = `${range.value}%`;
      range.setAttribute("aria-valuetext", `${range.value}%`);
      part(fig, "stage").replaceChildren(svg(W, H, `割合が高いほど短いことを表す曲線。はいは ${bitText(yes)}、いいえは ${bitText(no)}`,
        ...[0, 2, 4, 6].flatMap((b) => [["path", { class: "l-line", d: `M60 ${y(b)}H${W - 20}` }], ["text", { class: "t-muted t-end", x: 52, y: y(b) + 5 }, String(b)]]),
        ["text", { class: "t-muted", x: 4, y: 20 }, "長さ(ビット)"],
        ["text", { class: "t-muted", x: 60, y: 218 }, "めったに出ない"], ["text", { class: "t-muted t-end", x: W - 20, y: 218 }, "いつも出る"],
        ["path", { class: "l-accent", d: curve }],
        ["circle", { class: "f-value", cx: x(p), cy: y(yes), r: 8 }], ["text", { class: "t-strong t-end", x: x(p) - 4, y: y(yes) - 14 }, "はい"],
        ["circle", { class: "f-mark", cx: x(1 - p), cy: y(no), r: 8 }], ["text", { class: "t-strong", x: x(1 - p) + 13, y: y(no) + 1 }, "いいえ"]));
      part(fig, "result").replaceChildren(...[["「はい」1 件", yes, "is-good"], ["「いいえ」1 件", no, "is-bad"], ["1 件の平均", mean, ""]].map(([name, value, kind]) =>
        el("div", { class: `result ${kind}` }, el("span", {}, name), el("b", {}, bitText(value)))));
      part(fig, "detail").textContent = p === 0.5 ? "半々では予想のしようがないので、平均は 1 ビットのままです。"
        : `1,000 件なら、ふつうは 125 バイトです。予想すると約 ${num(Math.round(mean * 125))} バイトになります。`;
    };
    range.addEventListener("input", render);
    render();
  }

  // 3. 線を狭める
  {
    const fig = figure("fig-line"), share = [0.5, 0.3, 0.2], starts = [0, 0.5, 0.8], limit = 6, left = 4, width = WIDE - 8;
    let picked = [0, 0, 2, 0];
    const spans = () => picked.reduce((all, k) => { const [lo, w] = all.at(-1); all.push([lo + w * starts[k], w * share[k]]); return all; }, [[0, 1]]);
    /** この範囲だけを指す、2 進数でいちばん短い数。後ろにどんなけたが続いても、範囲から出ない。 */
    const shortest = ([lo, w]) => { for (let k = 1; ; k++) { const v = Math.ceil(lo * 2 ** k - 1e-9); if ((v + 1) / 2 ** k <= lo + w + 1e-12) return { value: v / 2 ** k, digits: v.toString(2).padStart(k, "0") }; } };
    const buttons = countries.map((name, k) => el("button", { type: "button", onclick: () => { picked.push(k); render(); } }, `${name}(${Math.round(share[k] * 100)}%)`));
    const back = el("button", { type: "button", onclick: () => { picked.pop(); render(); } }, "1 つ消す");
    part(fig, "add").append(...buttons, back);

    function draw(shown) {
      const s = spans(), { value } = shortest(s.at(-1)), parts = [], gap = 62;
      picked.forEach((k, row) => {
        const y = 24 + row * gap, [lo, w] = s[row];
        if (row > 0) {
          const from = picked[row - 1], a = left + starts[from] * width, b = a + share[from] * width;
          parts.push(["path", { class: "zoom", d: `M${a} ${y - gap + 32}H${b}L${left + width} ${y}H${left}Z` }]);
        }
        countries.forEach((name, j) => {
          const x = left + starts[j] * width, dim = row < shown && j !== k ? " is-dim" : "";
          parts.push(["rect", { class: `s${j}${dim}`, x, y, width: share[j] * width, height: 32 }], ["text", { class: `t-mid${dim}`, x: x + share[j] * width / 2, y: y + 21 }, j === 1 ? "アメリカ" : name]);
        });
        if (row < shown) { const at = left + (value - lo) / w * width; parts.push(["path", { class: "l-ink needle", d: `M${at} ${y - 7}V${y + 39}` }]); }
      });
      part(fig, "stage").replaceChildren(svg(WIDE, Math.max(1, picked.length) * gap + 12, `${picked.map((k) => countries[k]).join("、")}の順に線を狭めた図`, ...parts));
    }
    function render() {
      const s = spans(), last = s.at(-1), n = shortest(last);
      buttons.forEach((b) => { b.disabled = picked.length >= limit; });
      back.disabled = picked.length <= 1;
      walk(fig, 0, 0, () => {}, () => {});       // 動いている途中なら止める
      draw(picked.length);
      part(fig, "read").replaceChildren();
      part(fig, "number").textContent = `0.${n.digits}`;
      part(fig, "detail").textContent = `${picked.length} 件(${picked.map((k) => countries[k]).join("、")})を、${n.digits.length} けたの 0 と 1 で表せました。`;
    }
    part(fig, "play").addEventListener("click", () => {
      const s = spans(), { value } = shortest(s.at(-1)), host = part(fig, "read");
      const line = (i) => el("li", {}, `点線は「${countries[picked[i]]}」の中にあります → ${countries[picked[i]]}。${i + 1 < picked.length ? "その部分を広げます。" : "これで全部読めました。"}`);
      host.replaceChildren();
      walk(fig, picked.length, 1100, (i) => { draw(i + 1); host.append(line(i)); }, () => { draw(picked.length); host.replaceChildren(...picked.map((_, i) => line(i))); });
    });
    render();
  }

  // 4. 本物の 1,000 件
  {
    const fig = figure("fig-real"), sales = window.Sales.make(1000), single = figure("fig-record"), range = part(single, "range");
    const hints = { currency: false, id: false, country: false, price: false };
    const names = { currency: "通貨 ← 国", id: "番号 ← 前との差", country: "国 ← 前の国", price: "価格 ← 同じ商品の前回" };
    const fields = { id: "番号", country: "国", currency: "通貨", item: "商品", price: "価格" };
    const show = { id: (v) => String(v), country: (v) => countries[v], currency: (v) => currencies[v], item: (v) => v, price: (v) => num(v) };
    let result;
    const buttons = Object.keys(names).map((key) => el("button", { type: "button", "aria-pressed": "false", onclick: (e) => { hints[key] = !hints[key]; e.currentTarget.setAttribute("aria-pressed", String(hints[key])); measure(); } }, names[key]));
    const every = el("button", { type: "button", onclick: () => { for (const k in hints) hints[k] = true; buttons.forEach((b) => b.setAttribute("aria-pressed", "true")); measure(); } }, "全部付ける");
    part(fig, "toggles").append(...buttons, every);

    function measure() {
      result = window.Sales.measure(sales, hints);
      part(fig, "total").replaceChildren(`${num(result.bytes.length)} バイト `, el("small", {}, `MemoryPack のまま: 29,174 バイト`));
      bars(part(fig, "bars"), Object.entries(fields).map(([key, name]) => [name, result.fields[key], `約 ${num(Math.round(result.fields[key] / 8))} バイト`, true]), 8000);
      const group = 25, sums = Array.from({ length: 1000 / group }, (_, g) => result.records.slice(g * group, (g + 1) * group).reduce((a, r) => a + Object.values(r).reduce((x, y) => x + y, 0), 0) / group);
      const top = Math.max(...sums), X = (i) => 60 + i * (WIDE - 80) / (sums.length - 1), Y = (v) => 150 - v / top * 120;
      part(fig, "stage").replaceChildren(svg(WIDE, 190, `1 件の長さの移り変わり。最初は ${one(sums[0])} ビット、最後は ${one(sums.at(-1))} ビット`,
        ["path", { class: "l-line", d: `M60 150H${WIDE - 20}` }], ["text", { class: "t-muted t-end", x: 52, y: 155 }, "0"], ["text", { class: "t-muted t-end", x: 52, y: Y(top) + 5 }, one(top)],
        ["text", { class: "t-muted", x: 4, y: 14 }, "1 件の平均(ビット)"], ["text", { class: "t-muted", x: 60, y: 176 }, "1 件目"], ["text", { class: "t-muted t-end", x: WIDE - 20, y: 176 }, "1,000 件目"],
        ["path", { class: "l-accent", d: sums.map((v, i) => `${i ? "L" : "M"}${X(i)} ${Y(v)}`).join("") }]));
      record();
    }
    function record() {
      const i = range.value - 1, costs = result.records[i], sum = Object.values(costs).reduce((a, b) => a + b, 0);
      part(single, "value").textContent = `${num(i + 1)} 件目`;
      part(single, "record").replaceChildren(
        ...Object.entries(fields).map(([key, name]) => el("tr", {}, el("td", {}, name), el("td", {}, show[key](sales[i][key])), el("td", {}, bitText(costs[key])))),
        el("tr", {}, el("th", { scope: "row" }, "合計"), el("td", {}, ""), el("td", {}, el("b", {}, bitText(sum)))));
    }
    range.addEventListener("input", record);
    measure();
  }

  // 5. コインの記録。1 つ前の結果をヒントにして書く。
  {
    const fig = figure("fig-quiz"), random = new NetRandom(1);
    const items = [
      ["でたらめな並び", Array.from({ length: 100 }, () => random.next(2)), false, "いちばん大きくなりました", "前の結果を見ても、次は半々のままです。予想が外れる分だけ、かえって少し大きくなります。"],
      ["表と裏が交互", Array.from({ length: 100 }, (_, i) => i % 2), true, "とても小さくなりました", "表と裏の数は半々です。でも「前が表なら次は裏」というヒントがあれば、ほとんど当たります。"],
      ["全部が表", Array(100).fill(0), true, "いちばん小さくなりました", "次も表だと、すぐに予想できます。最初の数回で覚えて、あとはほとんど何も書きません。"]
    ].map((x) => {
      const c = new Encoder(), tables = Array.from({ length: 3 }, bitTable);
      let previous = 2;
      for (const v of x[1]) { c.bit(v, tables[previous]); previous = v; }
      return [...x, c.bits];
    });
    quiz(part(fig, "choices"), items.map((x) => x[0]), (i) => {
      const [, data, good, title, text] = items[Math.max(0, i)];
      part(fig, "data").textContent = data.map((v) => (i < 0 ? "？" : "表裏"[v])).join("").replace(/(.{25})(?=.)/g, "$1\n");
      if (i >= 0) verdict(fig, good, title, text);
      hidden(part(fig, "bars"), i < 0, [["予想せずに書く", 100, "100 ビット", false], ...items.map((x, j) => [x[0], x[5], bitText(x[5]), i === j])]);
    });
  }
})();
