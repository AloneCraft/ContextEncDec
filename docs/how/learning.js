// 「予想は、どう上手になるのか」の図の動き。
(() => {
  "use strict";
  const { part, num, el, choices } = window.GuideKit;
  const { hidden, verdict, quiz, bars, bitText, chart } = window.LessonKit;
  const { Encoder, symbolTable, bitTable, chances, learn, copy, rate, NetRandom } = window.ContextCodec;
  const figure = (id) => document.getElementById(id);
  const percent = (p) => `${(100 * p).toFixed(p < 0.1 ? 1 : 0)}%`;

  // 1. 表を育てる
  {
    const fig = figure("fig-table"), names = ["りんご", "バナナ", "ぶどう", "メロン"], steps = [[1, "1 回目"], [2, "2 回目から"], [3, "4 回目から"], [4, "8 回目から"], [5, "16 回目から"], [6, "32 回目から"]];
    let table;
    const chips = steps.map(([r, text]) => el("span", { class: "chip" }, `${text} 1/${2 ** r}`));
    part(fig, "chips").append(...chips);
    function show(text) {
      const p = chances(table, 4), next = rate(table.n);
      bars(part(fig, "bars"), names.map((name, i) => [name, p[i], `${percent(p[i])} → ${bitText(-Math.log2(p[i]))}`, true]), 1);
      chips.forEach((c, i) => c.classList.toggle("is-on", steps[i][0] === next));
      part(fig, "detail").textContent = text;
    }
    function push(i, count = 1) {
      const before = chances(table, 4)[i], strength = rate(table.n);
      for (let n = 0; n < count; n++) learn(table, i);
      show(count === 1 ? `「${names[i]}」が出たので、${percent(before)} から ${percent(chances(table, 4)[i])} へ直しました。強さは 1/${2 ** strength} です。`
        : `「${names[i]}」が ${count} 回続いて、${percent(before)} から ${percent(chances(table, 4)[i])} になりました。`);
    }
    const reset = () => { table = symbolTable(4); show("まだ何も見ていないので、どれも同じ割合です。"); };
    part(fig, "push").append(...names.map((name, i) => el("button", { type: "button", onclick: () => push(i) }, name)));
    part(fig, "many").append(...names.slice(0, 2).map((name, i) => el("button", { type: "button", onclick: () => push(i, 10) }, `${name}を 10 回`)));
    part(fig, "again").addEventListener("click", reset);
    reset();
  }

  // 2. 覚える強さ。way が 0 なら本物、それ以外は強さを固定する。
  const ways = [["だんだん弱く(本物)", 0], ["いつも 1/2", 1], ["いつも 1/64", 6]];
  /** 「はい」が 0。表の割合の移り変わりと、書いた長さ。 */
  function follow(data, fixed) {
    const t = bitTable(), line = [t.p0 / 65536], cost = [];
    for (const v of data) {
      cost.push(-Math.log2(chances(t)[v]));
      if (fixed) t.p0 = Math.max(64, Math.min(65472, t.p0 + (v === 0 ? (65535 - t.p0) >> fixed : -(t.p0 >> fixed)))); else learn(t, v);
      line.push(t.p0 / 65536);
    }
    return { line, bits: cost.reduce((a, b) => a + b, 0) };
  }
  {
    const fig = figure("fig-rate"), total = 400;
    const make = (yes, seed) => { const r = new NetRandom(seed); return Array.from({ length: total }, (_, i) => (r.sample() < yes(i) ? 0 : 1)); };
    const kinds = [["ずっと 9 割が「はい」", () => 0.9], ["途中で逆になる", (i) => (i < 200 ? 0.9 : 0.1)], ["半々ででたらめ", () => 0.5]].map(([name, yes]) => {
      const data = make(yes, 5);
      return { name, truth: Array.from({ length: total + 1 }, (_, i) => yes(Math.min(i, total - 1))), results: ways.map(([, r]) => follow(data, r)) };
    });
    const words = [
      ["最初にすぐ覚え、その後は落ち着いています。", "1 回の外れで大きく揺れ、そのたびに損をします。", "落ち着いていますが、覚え終わるまでに 100 件以上かかります。"],
      ["逆になった後も、しばらくすると追い付きます。", "すぐに追い付きますが、ずっと揺れています。", "追い付きますが、最初に覚えるのが遅れます。"],
      ["ほぼ半々のままで、余計な損をしません。", "ない傾向を追いかけて、大きく損をします。", "ほぼ半々のままで、余計な損をしません。"]
    ];
    let data = 0, way = 0;
    const render = () => {
      const k = kinds[data];
      chart(part(fig, "stage"), `${ways[way][0]}で覚えたときの、予想の移り変わり`, [[k.truth, "l-ink needle"], [k.results[way].line, "l-accent"]],
        { max: 1, ticks: [[0, "0%"], [0.5, "50%"], [1, "100%"]], title: "予想した「はい」の割合", left: "1 件目", right: "400 件目" });
      part(fig, "detail").textContent = words[data][way];
      bars(part(fig, "bars"), ways.map(([name], i) => [name, k.results[i].bits, `${num(Math.round(k.results[i].bits))} ビット`, i === way]), Math.max(...k.results.map((r) => r.bits)));
    };
    choices(part(fig, "data"), kinds.map((k) => k.name), (i) => { data = i; render(); });
    choices(part(fig, "way"), ways.map((w) => w[0]), (i) => { way = i; render(); });
  }

  // 3. めったに出ない値
  {
    const fig = figure("fig-floor"), range = part(fig, "range"), table = symbolTable(3), same = [], other = [];
    for (let i = 0; i <= 300; i++) { const p = chances(table, 3); same.push(-Math.log2(p[0])); other.push(-Math.log2(p[1])); learn(table, 0); }
    const render = () => {
      const n = Number(range.value);
      part(fig, "value").textContent = `${n} 件`;
      chart(part(fig, "stage"), `${n} 件続いた後の長さ`, [[same, "l-accent"], [other, "l-ink"]], { max: 14, ticks: [[0, "0"], [5, "5"], [10, "10"]], title: "長さ(ビット)", left: "0 件", right: "300 件" },
        [[n, same[n], "同じ国"], [n, other[n], "別の国"]]);
      part(fig, "result").replaceChildren(...[["また同じ国なら", same[n], "is-good"], ["別の国(アメリカ)なら", other[n], "is-bad"]].map(([name, v, kind]) => el("div", { class: `result ${kind}` }, el("span", {}, name), el("b", {}, bitText(v)))));
    };
    range.addEventListener("input", render);
    render();
  }

  // 4. 急に逆になったとき
  {
    const fig = figure("fig-quiz"), c = new Encoder(), t = bitTable(), cost = [];
    for (let i = 0; i < 600; i++) { const before = c.bits; c.bit(i < 400 ? 0 : 1, t); cost.push(c.bits - before); }
    const mean = (a, b) => cost.slice(a, b).reduce((x, y) => x + y, 0) / (b - a);
    const rows = [["逆になる直前", mean(390, 400)], ["逆になってすぐの 10 件", mean(400, 410)], ["100 件ほど後", mean(500, 510)], ["200 件ほど後", mean(590, 600)]];
    const items = [["読めなくなる", false, "いいえ、読めます", "めったに出ない値にも、幅を残しています。長くはなりますが、必ず書けます。"],
      ["しばらく長くなり、やがて短く戻る", true, "そのとおりです", "表は、いつまでも少しずつ動きます。新しい傾向に合わせて、また短くなります。"],
      ["ずっと長いまま", false, "いいえ、戻ります", "表は、最後まで直し続けます。32 回目からも 1/64 ずつ動くので、追い付きます。"]];
    quiz(part(fig, "choices"), items.map((x) => x[0]), (i) => {
      if (i >= 0) verdict(fig, ...items[i].slice(1));
      hidden(part(fig, "bars"), i < 0, rows.map(([name, v]) => [name, v, `1 件 ${bitText(v)}`, true]));
    });
  }
})();
