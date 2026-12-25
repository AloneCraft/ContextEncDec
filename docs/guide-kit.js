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

  /** 図に番号を付け、操作の板(.dock)がどの図の物か、どこを変えたかを見せる。 */
  function docks() {
    const figs = [...document.querySelectorAll(".fig")];
    const ja = !document.documentElement.lang.startsWith("en");
    let active = null, used = null;
    const activate = (fig) => {
      if (fig === active) return;
      active?.classList.remove("is-active");
      fig?.classList.add("is-active");
      active = fig;
    };
    /** いちばん大きく見えている図を選ぶ。いま触っている図は、板が見えている間は変えない。 */
    const choose = () => {
      const dock = used?.querySelector(".dock")?.getBoundingClientRect();
      if (dock && dock.top >= 0 && dock.bottom <= innerHeight + 1 && used === active) return;
      let best = null, most = 0;
      for (const fig of figs) {
        const r = fig.getBoundingClientRect(), seen = Math.min(r.bottom, innerHeight) - Math.max(r.top, 0);
        if (seen > most + 1) { best = fig; most = seen; }
      }
      activate(best);
    };
    let waiting = false;
    const later = () => { if (!waiting) { waiting = true; requestAnimationFrame(() => { waiting = false; choose(); }); } };
    addEventListener("scroll", () => { later(); }, { passive: true });
    addEventListener("resize", later);

    figs.forEach((fig, i) => {
      const title = fig.querySelector("figcaption strong"), dock = fig.querySelector(".dock"), no = `${ja ? "図" : "Figure"} ${i + 1}`;
      const caption = title.textContent;
      title.prepend(el("span", { class: "fig-no" }, no));
      const use = () => { used = fig; activate(fig); };
      fig.addEventListener("pointerdown", use);
      fig.addEventListener("focusin", (e) => { if (e.target.matches(":focus-visible")) use(); });
      if (!dock) return;
      const where = el("span", { class: "dock-where" });
      dock.prepend(el("div", { class: "dock-head" }, el("span", { class: "fig-no" }, no), el("span", {}, caption), where));

      // 変わった所を囲む。書き直しても中身が同じ所は、変わったことにしない。
      const parts = [...fig.querySelectorAll("[data-role], canvas")].filter((p) => !dock.contains(p) && !p.parentElement.closest("[data-role]"));
      // 横に送れる表は、囲みが欠けないように外側の箱を囲む。
      const frameOf = (p) => p.closest(".scroll") ?? p.closest("table") ?? p;
      const look = (p) => (p.tagName === "CANVAS" ? p.toDataURL() : p.tagName === "IFRAME" ? {} : `${p.hidden}${p.innerHTML}${p.innerText}`);
      let before = new Map(), timer = 0, frame = 0, acted = false;
      const compare = () => {
        const first = acted;
        frame = 0;
        acted = false;
        const changed = parts.filter((p) => { const now = look(p), was = before.get(p); before.set(p, now); return now !== was; });
        if (!changed.length) return;
        changed.forEach((p) => frameOf(p).classList.add("is-changed"));
        const line = dock.getBoundingClientRect().top, rects = changed.map((p) => p.getBoundingClientRect());
        const visible = rects.some((r) => r.bottom > 20 && r.top < Math.min(line, innerHeight) - 20);
        where.textContent = visible ? "" : rects.every((r) => r.bottom <= 20) ? (ja ? "↑ 上の絵が変わりました" : "↑ Changed above") : (ja ? "↓ 下の絵が変わりました" : "↓ Changed below");
        // 操作で図が短くなり、板が画面の上へ出たら、見える所まで戻す。動きの続きでは戻さない(次の図へ進んだ人を引き戻すため)。
        if (first && line < 0) fig.scrollIntoView({ block: "end" });
        clearTimeout(timer);
        timer = setTimeout(() => { fig.querySelectorAll(".is-changed").forEach((p) => p.classList.remove("is-changed")); where.textContent = ""; }, 1500);
      };
      let until = 0;
      const soon = () => { frame ||= requestAnimationFrame(compare); };
      const start = () => { if (performance.now() > until) before = new Map(parts.map((p) => [p, look(p)])); until = performance.now() + 1500; };
      // 選択ボタンは click が届く前に切り替わるので、押した時点の中身も覚える。
      for (const type of ["pointerdown", "keydown"]) dock.addEventListener(type, start, true);
      for (const type of ["input", "click"]) {
        dock.addEventListener(type, start, true);
        dock.addEventListener(type, () => { acted = true; soon(); });
      }
      new MutationObserver((list) => {
        if (performance.now() > until || !list.some((m) => m.attributeName !== "class" || !parts.some((p) => frameOf(p) === m.target))) return;
        until = performance.now() + 1500;
        soon();
      }).observe(fig, { subtree: true, childList: true, characterData: true, attributes: true });
    });
    choose();
  }
  if (document.readyState === "complete") docks(); else addEventListener("load", docks);

  return { part, num, el, choices, stepper, walk, statusMap };
})();
