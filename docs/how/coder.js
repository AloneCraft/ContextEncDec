// 「計算を 1 歩ずつ見る」の図の動き。
(() => {
  "use strict";
  const { part, num, el } = window.GuideKit;
  const { WIDE, svg, bars, hidden, verdict, quiz, bitText, strip } = window.LessonKit;
  const { Encoder, symbolTable, bitTable, bounds } = window.ContextCodec;
  const { countries } = window.Sales;
  const figure = (id) => document.getElementById(id);
  const hex = (v, size = 16) => v.toString(16).toUpperCase().padStart(size, "0");
  const byteBox = (text, kind) => el("span", { class: `byte ${kind}` }, text);

  // 1. 60 件の国を、ヒントなしの 1 つの表で書く。
  {
    const fig = figure("fig-steps"), range = part(fig, "range"), answers = window.Sales.make(60, 7).map((s) => s.country);
    const c = new Encoder(), t = symbolTable(3), steps = [{ low: c.low, range: c.range, out: 0 }];
    for (const v of answers) {
      const f = [0, ...bounds(t).slice(0, 2), 32768], before = c.range, low = c.low, bits = c.bits;
      c.symbol(v, t);
      const cost = c.bits - bits, narrowed = Number(before) * 2 ** -cost;
      steps.push({ v, shares: [0, 1, 2].map((i) => (f[i + 1] - f[i]) / 32768), cost, before, start: low, narrowed, moved: c.range > before, low: c.low, range: c.range, count: c.bytes.length + 4 * c.pending });
    }
    const bytes = c.finish(), digits = (r) => Math.log2(Number(r));
    const render = () => {
      const n = Number(range.value), s = steps[n], sent = s.count ?? 0, room = digits(s.range);
      part(fig, "value").textContent = `${n} 件`;
      part(fig, "play").disabled = n === 60;
      if (n === 0) part(fig, "stage").replaceChildren(el("p", { class: "note" }, "まだ何も書いていません。")); else strip(part(fig, "stage"), `${countries[s.v]}を選んだ`, countries, s.shares, { on: s.v });
      bars(part(fig, "room"), [[`2 進数で約 ${Math.round(room)} けた`, room - 32, "", true]], 32);
      part(fig, "bytes").replaceChildren(...Array.from({ length: Math.ceil(steps[60].count / 4) * 4 }, (_, i) => byteBox(i < sent ? hex(BigInt(bytes[i]), 2) : "", i < sent ? "k-value" : "k-pad")));
      part(fig, "detail").textContent = n === 0 ? "64 けたの幅から始めます。" : `${n} 件目は${countries[s.v]}。${bitText(s.cost)}分だけ狭めました。${s.moved ? "残りが 32 けたを切ったので、4 バイトを外へ出して広げ直しました。" : ""}`;
      part(fig, "numbers").replaceChildren(...(n === 0 ? [["始まり", hex(s.low)], ["幅", hex(s.range)]] : [
        ["狭める前の幅", hex(s.before)], [`${countries[s.v]}の割合`, `${num(Math.round(s.shares[s.v] * 32768))} / 32,768`], ["狭めた後の始まり", hex(s.low)], [s.moved ? "広げ直した幅" : "狭めた後の幅", hex(s.range)]
      ]).map(([a, b]) => el("tr", {}, el("th", { scope: "row" }, a), el("td", {}, el("code", {}, b)))));
    };
    range.addEventListener("input", render);
    part(fig, "play").addEventListener("click", () => { range.value = Number(range.value) + 1; render(); });
    render();
  }

  // 2. くり上がり。10 進数で、手元の 3 けたと計算中の 2 けたを見せる。
  {
    const fig = figure("fig-carry"), range = part(fig, "range"), box = WIDE < 500 ? 34 : 50;
    const render = () => {
      const add = Number(range.value), sum = 499 * 100 + 83 + add, carry = 83 + add >= 100, text = String(sum), parts = [];
      const draw = (y, digits, title, marks) => {
        parts.push(["text", { class: "t-muted", x: 4, y: y - 8 }, title]);
        [...digits].forEach((d, i) => { const x = 4 + i * (box + 4) + (i > 1 ? 10 : 0) + (i > 4 ? 10 : 0); parts.push(["rect", { class: marks(i), x, y, width: box, height: 38, rx: 4 }], ["text", { class: "f-num", x: x + box / 2, y: y + 26 }, d]); });
      };
      draw(26, "2749983", "足す前", (i) => (i < 2 ? "f-name" : i < 5 ? "f-mark" : "f-value"));
      draw(100, `27${text}`, `${add} を足した後`, (i) => (i < 2 ? "f-name" : i < 5 ? "f-mark" : "f-value"));
      part(fig, "value").textContent = String(add);
      part(fig, "stage").replaceChildren(svg(WIDE, 178, `足す前は 27 499 83、足した後は 27 ${text.slice(0, 3)} ${text.slice(3)}`, ...parts,
        ...[["f-name", "もう出した"], ["f-mark", "手元で待つ"], ["f-value", "計算中"]].flatMap(([kind, name], i) => [["rect", { class: kind, x: 4 + i * (WIDE / 3 - 4), y: 156, width: 14, height: 14 }], ["text", { x: 23 + i * (WIDE / 3 - 4), y: 168 }, name]])));
      part(fig, "detail").textContent = carry ? "くり上がって、待っていた 499 が 500 に変わりました。もう出した 27 は、変わりません。" : "くり上がりません。待っている 499 は、そのままです。";
    };
    range.addEventListener("input", render);
    render();
  }

  // 3. 終わり方(仕様書 6.3 節)
  {
    const fig = figure("fig-tail"), range = part(fig, "range"), low = 0x3A7F51C2D4E68B19n;
    const render = () => {
      const u = Number(range.value), width = 1n << BigInt(u), k = Math.floor((64 - (u - 1) + 7) / 8), below = (1n << BigInt(64 - 8 * k)) - 1n, v = (low + below) & ~below;
      const row = (name, value, kind) => el("div", { class: "strip" }, el("div", { class: "strip-head" }, el("b", {}, name)), el("div", { class: "bytes" }, ...hex(value).match(/../g).map((b, i) => byteBox(b, kind(i)))));
      part(fig, "value").textContent = `${u} けた`;
      part(fig, "rows").replaceChildren(row("選べる範囲の始まり", low, () => "k-name"), row("選べる範囲の終わり", low + width - 1n, () => "k-name"), row("この中で、いちばん短い数", v, (i) => (i < k ? "k-value" : "k-pad")));
      part(fig, "detail").textContent = `書くのは、色の付いた ${k} バイトだけです。後ろの 0 は書きません。`;
    };
    range.addEventListener("input", render);
    render();
  }

  // 4. 1,000 件の「はい」
  {
    const fig = figure("fig-quiz"), size = (data) => { const c = new Encoder(), t = bitTable(); for (const v of data) c.bit(v, t); return c.finish().length; };
    const yes = size(Array(1000).fill(0)), items = [["125 バイト", false, "もっと小さくなります", "1 件 1 ビットより短く書けます。"], ["40 バイトくらい", false, "もっと小さくなります", "何度も続くと、1 件はほぼ 0 ビットになります。"], ["10 バイトより小さい", true, "そのとおりです", `${yes} バイトになりました。最初の数回で覚えて、その後は線がほとんど狭まりません。`]];
    quiz(part(fig, "choices"), items.map((x) => x[0]), (i) => {
      if (i >= 0) verdict(fig, ...items[i].slice(1));
      hidden(part(fig, "bars"), i < 0, [["1 件 1 ビット", 125, "125 バイト", false], ["ContextEncDec", yes, `${yes} バイト`, true]]);
    });
  }
})();
