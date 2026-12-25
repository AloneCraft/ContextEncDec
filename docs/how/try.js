// 「自分の表で試す」の図の動き。計算は table.js。
(() => {
  "use strict";
  const { part, num, el } = window.GuideKit;
  const { bars } = window.LessonKit;
  const { NetRandom } = window.ContextCodec;
  const { analyze, waysOf, hintsOf, measure, choose, plain, csharp, MAX_ROWS } = window.TableCodec;
  const { make, countries, currencies } = window.Sales;
  const fig = document.getElementById("fig-try"), csv = part(fig, "csv"), sample = part(fig, "sample"), column = part(fig, "column"), way = part(fig, "way"), hint = part(fig, "hint");
  const text = (head, rows) => [head, ...rows].map((r) => r.join(",")).join("\n");
  const two = (n) => String(n).padStart(2, "0");

  const samples = {
    "売上": () => text(["番号", "国", "通貨", "商品", "価格"], make(300).map((s) => [s.id, countries[s.country], currencies[s.currency], s.item, s.price])),
    "気温": () => { const r = new NetRandom(8), places = ["東京", "札幌", "那覇"], now = [185, 72, 240]; return text(["分", "場所", "気温"], Array.from({ length: 300 }, (_, i) => { const k = i % 3; now[k] += r.next(-2, 3); return [Math.floor(i / 3) * 10, places[k], (now[k] / 10).toFixed(1)]; })); },
    "アクセス記録": () => { const r = new NetRandom(9), pages = ["/index.html", "/guide/start.html", "/guide/usage.html", "/api/list.html", "/images/logo.png"], sizes = [5120, 18230, 24411, 90122, 3301]; let t = 32400; return text(["時刻", "ページ", "結果", "大きさ"], Array.from({ length: 300 }, () => { t += r.next(1, 9); const k = Math.min(r.next(5), r.next(5)), bad = r.next(20) === 0; return [`${two(Math.floor(t / 3600))}:${two(Math.floor(t / 60) % 60)}:${two(t % 60)}`, pages[k], bad ? 404 : 200, bad ? 312 : sizes[k]]; })); }
  };
  const own = "自分の CSV";
  let table, settings, shown = 0, turn = 0;

  const options = (select, items, value) => { select.replaceChildren(...items.map(([v, name]) => el("option", { value: v }, name))); select.value = value; };
  async function gzip(source) {
    if (!globalThis.CompressionStream) return null;
    return (await new Response(new Blob([source]).stream().pipeThrough(new CompressionStream("gzip"))).arrayBuffer()).byteLength;
  }
  function picks() {
    const c = table.columns;
    options(column, c.map((x) => [x.index, x.name]), shown);
    options(way, waysOf(c, shown), settings[shown].way);
    options(hint, hintsOf(c, shown), settings[shown].hint);
  }
  async function render() {
    const mine = ++turn, c = table.columns;
    const usable = c.length > 0 && table.rows > 0;
    for (const x of [column, way, hint, part(fig, "auto"), part(fig, "clear")]) x.disabled = !usable;
    if (!usable) { part(fig, "total").textContent = "表がありません"; part(fig, "detail").textContent = "CSV を入れてください。"; part(fig, "columns").replaceChildren(); part(fig, "bars").replaceChildren(); part(fig, "code").textContent = ""; return; }
    picks();
    const r = measure(c, settings), total = r.body + r.list, source = [c.map((x) => x.name), ...c[0].values.map((_, i) => c.map((x) => x.values[i]))].map((x) => x.join(",")).join("\n");
    const raw = new TextEncoder().encode(source).length, name = (list, v) => list.find(([k]) => k === v)?.[1];
    part(fig, "columns").replaceChildren(el("thead", {}, el("tr", {}, ...["列", "種類の数", "書き方", "ヒント", "大きさ"].map((x) => el("th", { scope: "col" }, x)))),
      el("tbody", {}, ...c.map((x, i) => el("tr", i === shown ? { class: "is-on" } : {}, el("th", { scope: "row" }, x.name), el("td", {}, num(x.kinds.length)), el("td", {}, name(waysOf(c, i), settings[i].way)), el("td", {}, name(hintsOf(c, i), settings[i].hint)), el("td", {}, `${num(Math.ceil(r.cost[i] / 8))} バイト`)))));
    part(fig, "total").replaceChildren(`${num(total)} バイト `, el("small", {}, `CSV のまま: ${num(raw)} バイト`));
    part(fig, "detail").textContent = `${num(table.rows)} 行。${r.same ? "読み戻して、元と同じになることも確かめました。" : "読み戻すと、元と違いました。"}${r.list ? `番号と値の対応 ${num(r.list)} バイトを含みます。` : ""}${table.cut ? `${num(MAX_ROWS)} 行より後は使っていません。` : ""}`;
    part(fig, "code").textContent = csharp(c, settings);
    const zip = await gzip(source);
    if (mine !== turn) return;
    bars(part(fig, "bars"), [["CSV のまま", raw, `${num(raw)} バイト`, false], ...(zip ? [["gzip で縮める", zip, `${num(zip)} バイト`, false]] : []), ["ContextEncDec", total, `${num(total)} バイト`, true]]);
  }
  function load() { table = analyze(csv.value); settings = plain(table.columns); shown = 0; render(); }

  options(sample, [...Object.keys(samples), own].map((k) => [k, k]), "売上");
  sample.addEventListener("change", () => { csv.value = samples[sample.value]?.() ?? ""; load(); });
  let timer = 0;
  csv.addEventListener("input", () => { sample.value = own; clearTimeout(timer); timer = setTimeout(load, 300); });
  column.addEventListener("change", () => { shown = Number(column.value); render(); });
  way.addEventListener("change", () => { settings[shown].way = way.value; render(); });
  hint.addEventListener("change", () => { settings[shown].hint = hint.value; render(); });
  part(fig, "clear").addEventListener("click", () => { settings = plain(table.columns); render(); });
  part(fig, "auto").addEventListener("click", async () => {
    const mine = ++turn, c = table.columns, best = [];
    for (let i = 0; i < c.length; i++) {
      part(fig, "total").textContent = `調べています… ${i + 1} / ${c.length} 列`;
      await new Promise((r) => setTimeout(r));
      if (mine !== turn) return;
      best.push(choose(c, i));
    }
    settings = best;
    render();
  });
  part(fig, "open").addEventListener("click", () => {
    const file = el("input", { type: "file", accept: ".csv,.txt,text/csv", onchange: async () => { if (!file.files[0]) return; csv.value = (await file.files[0].text()).replace(/^\uFEFF/, "").split("\n").slice(0, MAX_ROWS + 1).join("\n"); sample.value = own; load(); } });
    file.click();
  });
  csv.value = samples["売上"]();
  load();
})();
