// 「図で分かる」ページの図が共通で使う小さな部品。ApexPack・Seamless・Omni・AIGameEngine で同じ内容を使う。
// 正本は AloneCraft/ApexPack の docs/guide-kit.js。直すときは正本を直し、ほかへ同じ内容を写す。
window.GuideKit = (() => {
  "use strict";

  /** 図の中の data-role を付けた要素。 */
  const part = (fig, role) => fig.querySelector(`[data-role="${role}"]`);
  const num = (n) => n.toLocaleString("ja-JP");

  /** 要素を作る。on で始まる名前は、イベントの処理。 */
  function el(tag, props = {}, ...children) {
    const node = document.createElement(tag);
    for (const [k, v] of Object.entries(props)) {
      if (k === "class") node.className = v;
      else if (k.startsWith("on")) node.addEventListener(k.slice(2), v);
      else node.setAttribute(k, v);
    }
    node.append(...children);
    return node;
  }

  /** どれか 1 つを選ぶボタンの並び。 */
  function choices(host, items, onPick, initial = 0) {
    const buttons = items.map((item, i) => el("button", { type: "button", onclick: () => pick(i) }, item));
    const pick = (i) => {
      buttons.forEach((b, j) => b.setAttribute("aria-pressed", String(i === j)));
      onPick(i);
    };
    host.replaceChildren(...buttons);
    pick(initial);
  }

  /** 「戻る」「次へ」で 1 段ずつ進む図。 */
  function stepper(fig, length, render) {
    let at = 0;
    const go = (to) => {
      at = to;
      part(fig, "count").textContent = `${at + 1} / ${length}`;
      part(fig, "prev").disabled = at === 0;
      part(fig, "next").disabled = at === length - 1;
      render(at);
    };
    part(fig, "prev").addEventListener("click", () => go(at - 1));
    part(fig, "next").addEventListener("click", () => go(at + 1));
    go(0);
  }

  const walking = new WeakMap();
  /** 0 から count - 1 まで順に onStep を呼び、最後に onEnd を呼ぶ。動きを減らす設定では、最後だけを見せる。 */
  function walk(fig, count, ms, onStep, onEnd) {
    clearTimeout(walking.get(fig));
    if (matchMedia("(prefers-reduced-motion: reduce)").matches) { onEnd(); return; }
    const step = (n) => {
      if (n === count) { onEnd(); return; }
      onStep(n);
      walking.set(fig, setTimeout(step, ms, n + 1));
    };
    step(0);
  }

  /** 状態で絞り込める一覧。items は [状態, 題, 説明]。 */
  function statusMap(fig, items, states = { done: "確認済み", untested: "未検証", idea: "検討中", no: "対応していない" }, all = "すべて") {
    const keys = [null, ...Object.keys(states)];
    choices(part(fig, "filters"), keys.map((k) => (k ? states[k] : all)), (i) => {
      part(fig, "items").replaceChildren(...items.filter((x) => !keys[i] || x[0] === keys[i]).map(([state, title, text]) =>
        el("li", {}, el("span", { class: `tag s-${state}` }, states[state]), el("b", {}, title), text)));
    });
  }

  return { part, num, el, choices, stepper, walk, statusMap };
})();
