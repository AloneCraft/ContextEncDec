// 「しくみを見る」ページの計算が、C# のライブラリと同じ結果になるかを確かめる。
// 使い方: node tools/check-lessons.mjs
// 期待する数は、C# で書いた大きさ。書き方の決まりを変えたら、C# で測り直して直す。
import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { existsSync, readFileSync, readdirSync } from "node:fs";
const require = createRequire(import.meta.url), how = new URL("../docs/how/", import.meta.url);
for (const name of ["codec", "sales", "table"]) require(new URL(`${name}.js`, how).pathname.replace(/^\/([A-Z]:)/i, "$1"));
const { List, NetRandom } = globalThis.ContextCodec, { make, measure, all, SaleModel, blank, countries, currencies, makeReadings, ReadingModel, emptyReading } = globalThis.Sales, T = globalThis.TableCodec;

// docs/examples/QuickStart.cs と Guide.md の 5 通りの大きさ
const sales = make(1000), hints = [{}, { currency: true }, { currency: true, id: true }, { currency: true, id: true, country: true }, all];
assert.deepEqual(hints.map((h) => measure(sales, h).bytes.length), [2556, 2369, 1389, 1291, 500]);
const list = new List(new SaleModel(all));
assert.deepEqual(list.decode(list.encode(sales), blank), sales);

// docs/examples/SmallMessages.cs の、練習なしと練習あり
const messages = Array.from({ length: 200 }, (_, i) => makeReadings(5, i)), small = new List(new ReadingModel());
const mean = () => (messages.reduce((a, m) => a + small.encode(m).length, 0) / 200).toFixed(1);
assert.equal(mean(), "9.7");
small.train(Array.from({ length: 500 }, (_, i) => makeReadings(5, 1000 + i)));
assert.equal(mean(), "4.7");
assert.deepEqual(messages.map((m) => small.decode(small.encode(m), emptyReading)), messages);

// 「自分の表で試す」の見本。大きさは、ページが出す C# のコードを実際に動かした結果。
const source = readFileSync(new URL("try.js", how), "utf8"), body = source.slice(source.indexOf("  const text = (head"), source.indexOf("  const own ="));
const samples = new Function("make", "countries", "currencies", "NetRandom", `${body}return samples;`)(make, countries, currencies, NetRandom), sizes = [];
for (const csv of Object.values(samples)) {
  const { columns } = T.analyze(csv());
  for (const settings of [T.plain(columns), columns.map((_, i) => T.choose(columns, i))]) { const m = T.measure(columns, settings); assert.ok(m.same); sizes.push(m.body); }
}
assert.deepEqual(sizes, [936, 145, 748, 141, 1374, 417]);
// 区切り、引用符、空の値、負の数、小数を含む表も、元に戻る。
const odd = T.analyze('名前,値,小数\n"a,""b""",-5,0.10\n,0,-0.25\n"改\n行",123456789012,3.00\n');
assert.ok(T.measure(odd.columns, odd.columns.map((_, i) => T.choose(odd.columns, i))).same);
assert.equal(odd.columns[0].values[0], 'a,"b"');

// ページの中のリンク、部品、図の番号が、実際にあるか。
for (const page of readdirSync(how).filter((x) => x.endsWith(".html"))) {
  const html = readFileSync(new URL(page, how), "utf8"), ids = new Set([...html.matchAll(/ id="([^"]+)"/g)].map((m) => m[1]));
  for (const [, link] of html.matchAll(/(?:href|src)="([^"]+)"/g)) {
    const [path, anchor] = link.split("#");
    if (/^https?:/.test(link)) continue;
    if (path === "") assert.ok(ids.has(anchor), `${page}: #${anchor} がない`);
    else if (!path.startsWith("../text/")) assert.ok(existsSync(new URL(path, how)), `${page}: ${path} がない`);
  }
  const script = page.replace(".html", ".js");
  if (existsSync(new URL(script, how))) for (const [, id] of readFileSync(new URL(script, how), "utf8").matchAll(/(?:figure|getElementById)\("([^"]+)"\)/g)) assert.ok(ids.has(id), `${script}: ${id} の図が ${page} にない`);
}
console.log("計算は、C# の結果と同じです。リンクと図もそろっています。");
