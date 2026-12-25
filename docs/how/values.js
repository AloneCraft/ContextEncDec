// 「数と文字の書き方」の図の動き。
(() => {
  "use strict";
  const { part, num, el, choices } = window.GuideKit;
  const { WIDE, svg, bars, hidden, verdict, quiz, bitText, chart } = window.LessonKit;
  const { Encoder, Model, NetRandom } = window.ContextCodec;
  const figure = (id) => document.getElementById(id);
  const sizeOf = (run) => { const c = new Encoder(); run(c, new Model()); return c.finish().length; };

  // 1. 数を 3 つに分ける(仕様書 5.1 節)
  {
    const fig = figure("fig-int"), range = part(fig, "range"), minus = part(fig, "minus");
    const list = [0, 1, 2, 3, 5, 8, 10, 25, 50, 100, 255, 500, 1000, 5000, 12345, 30000, 65535, 100000, 300000, 1000000, 5000000];
    const render = () => {
      const n = list[range.value], v = minus.checked && n ? -n : n, code = minus.checked ? (v >= 0 ? v * 2 : v * -2 - 1) : v;
      const digits = code ? code.toString(2) : "", rest = digits.slice(1), head = rest.slice(0, 4), tail = rest.slice(4), w = Math.min(24, (WIDE - 8) / Math.max(1, digits.length));
      part(fig, "value").textContent = num(v);
      const boxes = [...digits].map((d, i) => [["rect", { class: i === 0 ? "f-name" : i < 5 ? "f-value" : "f-bg", x: 4 + i * w, y: 26, width: w - 1.6, height: 34 }], ["text", { class: "f-num", x: 4 + i * w + w / 2 - 0.8, y: 49, style: `font-size:${Math.min(18, w * 0.95)}px` }, d]]).flat();
      part(fig, "stage").replaceChildren(svg(WIDE, 72, `${num(code)} を 2 進数で書くと ${digits || 0}`, ["text", { class: "t-muted", x: 4, y: 16 }, digits ? `2 進数で ${digits.length} けた${minus.checked ? `(番号 ${num(code)} に直した後)` : ""}` : "0 には、けたがありません"], ...boxes));
      const rows = [["けた数", `${digits.length} けた`, "予想して書く"], ["先頭の 1", digits ? "1" : "なし", "書かない(必ず 1)"], ["次の 4 けたまで", head || "なし", head ? "予想して書く" : "書かない"], ["残り", tail || "なし", tail ? `そのまま書く(${tail.length} ビット)` : "書かない"]];
      part(fig, "rows").replaceChildren(...rows.map((r) => el("tr", {}, ...r.map((x, i) => el("td", {}, i === 1 ? el("code", {}, x) : x)))));
      part(fig, "detail").textContent = tail ? `予想できないのは、残りの ${tail.length} ビットだけです。ふつうの整数は、いつも 32 ビット使います。` : "すべての部品を予想できます。ふつうの整数は、いつも 32 ビット使います。";
    };
    range.addEventListener("input", render);
    minus.addEventListener("change", render);
    render();
  }

  // 2. 差で書く
  {
    const fig = figure("fig-diff"), r = new NetRandom(2);
    let at = 200;
    const series = [
      ["伝票番号", Array.from({ length: 100 }, (_, i) => 5000 + i), "差は、いつも 1 です。ほとんど何も書かなくて済みます。"],
      ["気温", Array.from({ length: 100 }, () => (at += r.next(-3, 4))), "差は小さな数です。けた数が減り、しかも予想できます。"],
      ["でたらめな数", Array.from({ length: 100 }, () => r.next(1000)), "となりどうしに関係がないので、差のほうが広く散らばります。そのまま書くほうが小さくなります。"]
    ];
    choices(part(fig, "choices"), series.map((s) => s[0]), (i) => {
      const [name, v, text] = series[i], d = v.map((x, k) => x - (v[k - 1] ?? 0)), shown = d.map((x, k) => (k ? x : d[1])), lo = Math.min(...v), hi = Math.max(...v), top = Math.max(...shown.map(Math.abs), 5);
      const plain = sizeOf((c, m) => { const n = m.integer(); for (const x of v) n.code(c, x); }), delta = sizeOf((c, m) => { const n = m.integer(); for (const x of d) n.codeSigned(c, x); });
      const axis = { left: "1 件目", right: "100 件目" };
      chart(part(fig, "plain"), `${name}の値`, [[v, "l-accent"]], { ...axis, min: lo === hi ? lo - 1 : lo, max: hi, ticks: [[lo, num(lo)], [hi, num(hi)]], title: "" }, [], 130);
      chart(part(fig, "delta"), `${name}の差`, [[shown, "l-accent"]], { ...axis, min: -top, max: top, ticks: [[-top, num(-top)], [0, "0"], [top, num(top)]], title: "" }, [], 130);
      bars(part(fig, "bars"), [["ふつうの整数(4 バイトずつ)", 400, "400 バイト", false], ["そのまま書く", plain, `${plain} バイト`, plain < delta], ["差で書く", delta, `${delta} バイト`, delta <= plain]]);
      part(fig, "detail").textContent = text;
    });
  }

  // 3. 同じ言葉は番号で
  {
    const fig = figure("fig-text"), words = ["東京", "大阪", "京都", "東京都"], limit = 10, utf8 = new TextEncoder();
    let c, text, seen, rows, buttons;
    const add = (word) => {
      const before = c.bits, back = seen.length - 1 - seen.indexOf(word), known = seen.includes(word);
      text.code(c, word);
      if (!known) seen.push(word);
      const size = utf8.encode(word).length;
      rows.push([word, known ? (back ? `番号 ${back}(${back} 個前に覚えた言葉)` : "番号 0(最後に覚えた言葉)") : `初めて。${size} バイトを 1 つずつ`, bitText(c.bits - before)]);
      render();
    };
    const render = () => {
      part(fig, "rows").replaceChildren(...rows.map((r) => el("tr", {}, ...r.map((x) => el("td", {}, x)))));
      const plain = rows.reduce((a, [w]) => a + utf8.encode(w).length, 0);
      part(fig, "total").replaceChildren(`${num(Math.ceil(c.bits / 8))} バイト `, el("small", {}, `文字だけを並べると ${num(plain)} バイト`));
      buttons.forEach((b) => { b.disabled = rows.length >= limit; });
    };
    const reset = () => { c = new Encoder(); text = new Model().text(); seen = []; rows = []; ["東京", "大阪", "東京"].forEach(add); };
    buttons = words.map((w) => el("button", { type: "button", onclick: () => add(w) }, w));
    part(fig, "words").append(...buttons);
    part(fig, "again").addEventListener("click", reset);
    reset();
  }

  // 4. 前の並びから当てる(仕様書 5.2 節の「繰返し予想」)
  {
    const fig = figure("fig-repeat"), range = part(fig, "range"), on = part(fig, "on");
    const names = ["Home", "About", "Login", "Users", "UserEdit", "Orders", "OrderEdit", "Settings"], lines = names.flatMap((n) => [`src/Shop.Web/Pages/${n}.razor`, `src/Shop.Web/Pages/${n}.razor.cs`]);
    /** 1 行ごとに、書いた記号の並びも残す。 */
    const write = (list, repeats) => {
      let all;
      const c = new Encoder((s) => all.push(s)), text = new Model().text(1, repeats);
      const out = list.map((line) => { all = []; text.code(c, line); return { line, all }; });
      return { size: c.finish().length, out };
    };
    /** 記号の並びの後ろから、1 文字ずつの印を決める。外れなら bit の後に symbol が 2 つ、当たりなら bit だけ。 */
    const marksOf = ({ line, all }) => {
      const marks = [];
      let i = all.length - 1;
      while (marks.length < line.length) {
        if (all[i].kind === "bit") { marks.push(1); i--; } else { i -= 2; if (all[i]?.kind === "bit" && all[i].value === 0) { marks.push(0); i--; } else marks.push(-1); }
      }
      return marks.reverse();
    };
    const render = () => {
      const n = Number(range.value), list = lines.slice(0, n), now = write(list, on.checked), other = write(list, !on.checked);
      part(fig, "value").textContent = `${n} 行`;
      part(fig, "lines").replaceChildren(...now.out.map((o) => { const m = on.checked ? marksOf(o) : []; return el("li", {}, ...[...o.line].map((ch, k) => el("span", { class: m[k] === 1 ? "k-value" : m[k] === 0 ? "k-mark" : "" }, ch))); }));
      const raw = list.join("").length, a = on.checked ? now.size : other.size, b = on.checked ? other.size : now.size;
      bars(part(fig, "bars"), [["文字だけを並べる", raw, `${num(raw)} バイト`, false], ["前の並びから予想しない", b, `${num(b)} バイト`, !on.checked], ["前の並びから予想する", a, `${num(a)} バイト`, on.checked]]);
    };
    range.addEventListener("input", render);
    on.addEventListener("change", render);
    render();
  }

  // 5. いちばん大きくなる並び
  {
    const fig = figure("fig-quiz"), r = new NetRandom(4), many = Array.from({ length: 100 }, () => r.next(2) * 1000000);
    const items = [
      ["1000 から 1 ずつ増える", sizeOf((c, m) => { const n = m.integer(); let last = 0; for (let i = 0; i < 100; i++) { n.codeSigned(c, 1000 + i - last); last = 1000 + i; } }), false, "いちばん小さくなります", "差は、いつも 1 です。すぐに予想できます。"],
      ["0 から 9 が、でたらめ", sizeOf((c, m) => { const n = m.integer(); for (let i = 0; i < 100; i++) n.code(c, r.next(10)); }), false, "2 番目です", "予想はできません。でも数が小さいので、1 件は 4 ビット前後で済みます。"],
      ["0 か 1,000,000 が、でたらめ", sizeOf((c, m) => { const n = m.integer(); for (const v of many) n.code(c, v); }), true, "そのとおりです", `けた数は予想できても、残りのけたは毎回そのまま書くからです。種類が 2 つだけなら、番号に直して Symbols で書きます。${sizeOf((c, m) => { const n = m.symbols(2); for (const v of many) n.code(c, v ? 1 : 0); })} バイトになります。`]
    ];
    quiz(part(fig, "choices"), items.map((x) => x[0]), (i) => {
      if (i >= 0) verdict(fig, ...items[i].slice(2));
      hidden(part(fig, "bars"), i < 0, items.map((x, j) => [x[0], x[1], `${num(x[1])} バイト`, i === j]));
    });
  }
})();
