// 「しくみを見る」ページの図が使う小さな部品。guide-kit.js の後に読み込む。
window.LessonKit = (() => {
  "use strict";
  const { part, el, choices } = window.GuideKit;
  /** 図の横幅。スマートフォンでは狭く描き、文字が小さくならないようにする。 */
  const WIDE = matchMedia("(max-width: 40rem)").matches ? 340 : 640;

  /** 線と点の図。children は [要素名, 属性, 文字]。 */
  function svg(width, height, label, ...children) {
    const make = (tag, props, ...inner) => {
      const node = document.createElementNS("http://www.w3.org/2000/svg", tag);
      for (const [k, v] of Object.entries(props)) node.setAttribute(k, v);
      node.append(...inner);
      return node;
    };
    return make("svg", { viewBox: `0 0 ${width} ${height}`, class: "draw", role: "img", "aria-label": label },
      ...children.map(([tag, props, text]) => make(tag, props, ...(text === undefined ? [] : [text]))));
  }
  /** 棒の一覧。rows は [名前, 値, 表示する文字, 目立たせるか]。 */
  function bars(host, rows, max = Math.max(...rows.map((r) => r[1]))) {
    host.replaceChildren(...rows.map(([name, value, text, main]) => el("div", { class: "bar-row" },
      el("div", { class: "bar-label" }, el("span", {}, name), el("span", {}, text)),
      el("div", { class: "bar-track" }, el("div", { class: main ? "bar" : "bar is-before", style: `width:${100 * value / max}%` })))));
  }
  /** 答えを選ぶ前は、名前だけを見せる。棒の場所は先に取り、選んだときに下の板が動かないようにする。 */
  function hidden(host, isHidden, rows) {
    bars(host, isHidden ? rows.map(([name]) => [name, 0, "？"]) : rows, isHidden ? 1 : undefined);
  }
  function verdict(fig, good, title, text) {
    const box = part(fig, "verdict");
    box.className = `verdict ${good ? "is-good" : "is-bad"}`;
    box.replaceChildren(el("b", {}, title), text);
  }
  /** どれかを選ぶまで答えを見せない choices。onPick に -1 が来たら、まだ選んでいない。 */
  function quiz(host, items, onPick) {
    const box = part(host.closest(".fig"), "verdict");
    box.className = "verdict";
    box.textContent = "まだ選んでいません。";
    let ready = false;
    choices(host, items, (i) => { if (ready) onPick(i); });
    host.querySelector("[aria-pressed=true]").setAttribute("aria-pressed", "false");
    onPick(-1);
    ready = true;
  }
  /** 長さの表示。小さい値は、0 と見間違えないように細かく出す。 */
  const bitText = (x) => x < 0.01 ? "0.01 ビット未満" : `${x < 1 ? x.toFixed(2) : x.toLocaleString("ja-JP", { minimumFractionDigits: 1, maximumFractionDigits: 1 })} ビット`;
  /**
   * 折れ線の図。lines は [値の並び, class]、marks は [横の位置, 値, 文字]。
   * axis は { min, max, ticks: [[値, 文字]], left, right, title }。
   */
  function chart(host, label, lines, axis, marks = [], H = 200) {
    const n = Math.max(...lines.map((l) => l[0].length)) - 1, { min = 0, max } = axis;
    const x = (i) => 56 + i * (WIDE - 72) / n, y = (v) => H - 34 - (v - min) / (max - min) * (H - 64);
    host.replaceChildren(svg(WIDE, H, label,
      ...axis.ticks.flatMap(([v, t]) => [["path", { class: "l-line", d: `M56 ${y(v)}H${WIDE - 16}` }], ["text", { class: "t-muted t-end", x: 50, y: y(v) + 5 }, t]]),
      ["text", { class: "t-muted", x: 4, y: 14 }, axis.title], ["text", { class: "t-muted", x: 56, y: H - 8 }, axis.left], ["text", { class: "t-muted t-end", x: WIDE - 16, y: H - 8 }, axis.right],
      ...lines.map(([values, kind, props]) => ["path", { class: kind, ...props, d: values.map((v, i) => `${i ? "L" : "M"}${x(i).toFixed(1)} ${y(v).toFixed(1)}`).join("") }]),
      ...marks.flatMap(([i, v, t]) => [["circle", { class: "f-accent", cx: x(i), cy: y(v), r: 6 }], ["text", { class: `t-strong${x(i) > WIDE * 0.7 ? " t-end" : ""}`, x: x(i) + (x(i) > WIDE * 0.7 ? -10 : 10), y: Math.max(28, y(v) - 9) }, t]])));
  }
  /** 種類ごとの割合を、1 本の帯で見せる。needle は 0〜1 の位置に引く点線。 */
  function strip(host, label, names, shares, { on = -1, needle } = {}) {
    let at = 4;
    const width = WIDE - 8, inner = [];
    shares.forEach((p, i) => {
      const w = p * width, dim = on >= 0 && on !== i ? " is-dim" : "";
      inner.push(["rect", { class: `s${i % 3}${dim}`, x: at, y: 12, width: Math.max(0, w), height: 34 }]);
      if (w > names[i].length * 14 + 4) inner.push(["text", { class: `t-mid${dim}`, x: at + w / 2, y: 34 }, names[i]]);
      at += w;
    });
    if (needle !== undefined) inner.push(["path", { class: "l-ink needle", d: `M${4 + needle * width} 2V56` }]);
    host.replaceChildren(svg(WIDE, 60, label, ...inner));
  }
  return { WIDE, svg, bars, hidden, verdict, quiz, bitText, chart, strip };
})();
