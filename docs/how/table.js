// 表(CSV)を列ごとの書き方で縮める部品。画面には触らないので、試験からも使える。
globalThis.TableCodec = (() => {
  "use strict";
  const { Encoder, Model, List } = globalThis.ContextCodec;
  const MAX_ROWS = 2000, MAX_COLUMNS = 12, MAX_KINDS = 255;

  /** CSV を行の一覧にする。" で囲んだ値の中の区切りと改行も読む。 */
  function parse(text) {
    const rows = [];
    let row = [], cell = "", quoted = false;
    for (let i = 0; i < text.length; i++) {
      const ch = text[i];
      if (quoted) { if (ch !== '"') cell += ch; else if (text[i + 1] === '"') { cell += ch; i++; } else quoted = false; }
      else if (ch === '"' && cell === "") quoted = true;
      else if (ch === ",") { row.push(cell); cell = ""; }
      else if (ch === "\n") { row.push(cell); rows.push(row); row = []; cell = ""; }
      else if (ch !== "\r") cell += ch;
    }
    if (cell !== "" || row.length) { row.push(cell); rows.push(row); }
    return rows.filter((r) => r.length > 1 || r[0] !== "");
  }
  const number = /^-?\d{1,15}(\.\d{1,6})?$/;

  /** 列の性質を調べる。数の列では、小数点以下のけた数を places に入れる。 */
  function analyze(text) {
    let rows = parse(text);
    if (!rows.length) return { columns: [], rows: 0 };
    const head = !rows[0].some((x) => number.test(x)) && rows.length > 1, width = Math.min(MAX_COLUMNS, rows[0].length);
    const names = Array.from({ length: width }, (_, i) => (head && rows[0][i].trim()) || `列 ${i + 1}`);
    if (head) rows = rows.slice(1);
    const cut = rows.length > MAX_ROWS;
    rows = rows.slice(0, MAX_ROWS);
    const columns = names.map((name, i) => {
      const values = rows.map((r) => r[i] ?? ""), kinds = [...new Set(values)], places = number.test(values[0]) ? (values[0].split(".")[1] ?? "").length : 0;
      const column = { index: i, name, values, kinds, places, isNumber: false };
      column.isNumber = values.every((v) => number.test(v) && fromInt(column, toInt(column, v)) === v);
      return column;
    });
    return { columns, rows: rows.length, cut };
  }
  const toInt = (column, v) => Math.round(Number(v) * 10 ** column.places);
  const fromInt = (column, n) => (column.places ? (n / 10 ** column.places).toFixed(column.places) : String(n));

  /** その列で選べる書き方。[番号, 名前]。 */
  function waysOf(columns, i) {
    const c = columns[i], out = [];
    if (c.isNumber) out.push(["int", "数をそのまま"], ["diff", "前の行との差"], ...columns.slice(0, i).filter((x) => x.kinds.length < c.values.length).map((x) => [`by:${x.index}`, `同じ${x.name}の前回との差`]));
    else out.push(["text", "文字列"], ["repeats", "文字列(途中まで同じ)"]);
    if (c.kinds.length <= 256) out.push(["symbols", "種類の番号"]);
    return out;
  }
  const hintsOf = (columns, i) => [["none", "なし"], ...(columns[i].kinds.length <= MAX_KINDS ? [["prev", "前の行の値"]] : []), ...columns.slice(0, i).filter((x) => x.kinds.length <= MAX_KINDS).map((x) => [`col:${x.index}`, x.name])];

  /** 1 行の書き方。settings は列ごとの { way, hint }。only を渡すと、その列だけを書く。 */
  class RowModel {
    constructor(columns, settings, only = null) {
      const m = this.model = new Model();
      this.columns = columns; this.only = only; this.at = m.keep(0); this.cost = columns.map(() => 0);
      this.kindNo = columns.map((c) => new Map(c.kinds.map((v, i) => [v, i])));
      this.last = columns.map(() => m.keep(null));
      this.fields = columns.map((c, i) => {
        const { way, hint } = settings[i], from = hint === "prev" ? c : hint.startsWith("col:") ? columns[hint.slice(4)] : null;
        const contexts = from ? from.kinds.length + (hint === "prev" ? 1 : 0) : 1, by = way.startsWith("by:") ? Number(way.slice(3)) : -1;
        const context = (row) => (!from ? 0 : hint === "prev" ? (this.last[i].value === null ? c.kinds.length : this.kindNo[i].get(this.last[i].value)) : this.kindNo[from.index].get(row[from.index]));
        if (way === "symbols") { const s = m.symbols(c.kinds.length, contexts); return (e, v, row) => c.kinds[s.code(e, e.decoding ? 0 : this.kindNo[i].get(v), context(row))]; }
        if (way === "text" || way === "repeats") { const t = m.text(contexts, way === "repeats"); return (e, v, row) => t.code(e, v, context(row)); }
        const n = m.integer(by >= 0 ? contexts * 2 : contexts), map = by >= 0 ? m.keepMap() : null;
        return (e, v, row) => {
          const x = e.decoding ? 0 : toInt(c, v);
          let out;
          if (map) { const key = row[by], known = map.has(key), last = map.get(key) ?? 0; out = last + n.codeSigned(e, x - last, context(row) * 2 + (known ? 1 : 0)); map.set(key, out); }
          else { const last = way === "diff" && this.last[i].value !== null ? toInt(c, this.last[i].value) : 0; out = last + n.codeSigned(e, x - last, context(row)); }
          return fromInt(c, out);
        };
      });
    }
    reset() { this.model.reset(); }
    code(e, item) {
      const row = [];
      this.fields.forEach((field, i) => {
        if (this.only !== null && this.only !== i) { row[i] = this.columns[i].values[item]; return; }
        const before = e.bits;
        row[i] = field(e, e.decoding ? "" : this.columns[i].values[item], row);
        this.cost[i] += e.bits - before;
      });
      row.forEach((v, i) => { this.last[i].value = v; });
      return e.decoding ? row : item;
    }
  }
  /** 種類の番号を使う列では、番号と値の対応も 1 回だけ渡す。その大きさ。 */
  function listBytes(columns, settings) {
    const used = columns.filter((c, i) => settings[i].way === "symbols" || settings.some((s) => s.hint === `col:${i}`) || settings[i].hint === "prev");
    if (!used.length) return 0;
    const e = new Encoder(), text = new Model().text();
    for (const c of used) for (const v of c.kinds) text.code(e, v);
    return e.finish().length;
  }
  function measure(columns, settings) {
    const model = new RowModel(columns, settings), list = new List(model), items = columns[0].values.map((_, i) => i), bytes = list.encode(items), cost = model.cost.slice();
    const back = list.decode(bytes, 0), same = back.every((row, r) => row.every((v, i) => v === columns[i].values[r]));
    return { body: bytes.length, list: listBytes(columns, settings), cost, same };
  }
  /** 1 つの列だけを書いた長さ(ビット)。先頭の 1,000 行で比べる。 */
  function tryColumn(columns, i, setting) {
    const settings = columns.map((_, k) => (k === i ? setting : { way: "text", hint: "none" })), model = new RowModel(columns, settings, i), e = new Encoder();
    const rows = Math.min(1000, columns[i].values.length);
    for (let r = 0; r < rows; r++) model.code(e, r);
    const lists = setting.way === "symbols" ? 8 * listBytes([columns[i]], [{ way: "symbols", hint: "none" }]) : 0;
    return e.bits + lists;
  }
  /** いちばん小さい書き方を選ぶ。先に書き方、次にヒントを決める。 */
  function choose(columns, i) {
    const ways = waysOf(columns, i).map(([way]) => ({ way, hint: "none" })).map((s) => [tryColumn(columns, i, s), s]).sort((a, b) => a[0] - b[0]);
    let best = ways[0];
    for (const [, { way }] of ways.slice(0, 2)) for (const [hint] of hintsOf(columns, i).slice(1)) { const s = { way, hint }, bits = tryColumn(columns, i, s); if (bits < best[0] * 0.98) best = [bits, s]; }
    return best[1];
  }
  const plain = (columns) => columns.map((c) => ({ way: c.isNumber ? "int" : "text", hint: "none" }));

  /** 選んだ書き方を C# で表す。種類の番号を使う列は、値の一覧をコードに入れる。 */
  function csharp(columns, settings) {
    const id = (c) => { const s = c.name.replace(/[^\p{L}\p{N}_]/gu, ""); return /^\p{L}/u.test(s) ? s[0].toUpperCase() + s.slice(1) : `Column${c.index + 1}`; };
    const seen = new Map(), names = columns.map((c) => { const n = id(c), k = seen.get(n) ?? 0; seen.set(n, k + 1); return k ? `${n}${k + 1}` : n; });
    const q = (s) => JSON.stringify(s), type = (c) => (c.isNumber ? "long" : "string"), local = names.map((n) => `x${n}`), literal = (c, v) => (c.isNumber ? String(toInt(c, v)) : q(v));
    const numbered = columns.map((c, i) => settings[i].way === "symbols" || settings[i].hint === "prev" || settings.some((s) => s.hint === `col:${i}`));
    const fields = [], ctor = [], body = [], after = [];
    columns.forEach((c, i) => {
      const n = names[i], { way, hint } = settings[i], from = hint.startsWith("col:") ? Number(hint.slice(4)) : -1, by = way.startsWith("by:") ? Number(way.slice(3)) : -1;
      const contexts = hint === "prev" ? c.kinds.length + 1 : from >= 0 ? columns[from].kinds.length : 1, context = hint === "prev" ? `_prevNo${n}.Value` : from >= 0 ? `no${names[from]}` : "0";
      const args = (first, count) => [...first, ...(count > 1 ? [`contexts: ${count}`] : [])].join(", ");
      if (numbered[i]) fields.push(`private static readonly ${type(c)}[] s_${n} = [${c.kinds.map((v) => literal(c, v)).join(", ")}];`);
      if (way === "symbols") {
        fields.push(`private readonly SymbolModel _${n};`); ctor.push(`_${n} = Symbols(${args([c.kinds.length], contexts)});`);
        body.push(`int no${n} = _${n}.Code(ref c, TCoder.IsDecoding ? 0 : Array.IndexOf(s_${n}, v.${n}), ${context});`, `${type(c)} ${local[i]} = s_${n}[no${n}];`);
      } else if (!c.isNumber) {
        fields.push(`private readonly TextModel _${n};`); ctor.push(`_${n} = Text(${args([], contexts)}${way === "repeats" ? `${contexts > 1 ? ", " : ""}repeats: true` : ""});`);
        body.push(`string ${local[i]} = _${n}.Code(ref c, v.${n}, ${context});`);
      } else {
        fields.push(`private readonly IntModel _${n};`); ctor.push(`_${n} = Integer(${args([], by >= 0 ? contexts * 2 : contexts)});`);
        if (by >= 0) {
          fields.push(`private readonly KeptMap<${type(columns[by])}, long> _last${n};`); ctor.push(`_last${n} = KeepMap<${type(columns[by])}, long>();`);
          body.push(`bool known${n} = _last${n}.TryGet(${local[by]}, out long last${n});`, `long ${local[i]} = last${n} + _${n}.CodeSigned(ref c, v.${n} - last${n}, ${context === "0" ? "" : `${context} * 2 + `}(known${n} ? 1 : 0));`);
          after.push(`_last${n}.Set(${local[by]}, ${local[i]});`);
        } else if (way === "diff") {
          fields.push(`private readonly Kept<long> _prev${n};`); ctor.push(`_prev${n} = Keep(0L);`);
          body.push(`long ${local[i]} = _prev${n}.Value + _${n}.CodeSigned(ref c, v.${n} - _prev${n}.Value, ${context});`); after.push(`_prev${n}.Value = ${local[i]};`);
        } else body.push(`long ${local[i]} = _${n}.CodeSigned(ref c, v.${n}, ${context});`);
      }
      if (numbered[i] && way !== "symbols") body.push(`int no${n} = Array.IndexOf(s_${n}, ${local[i]});`);
      if (hint === "prev") { fields.push(`private readonly Kept<int> _prevNo${n};`); ctor.push(`_prevNo${n} = Keep(${c.kinds.length});`); after.push(`_prevNo${n}.Value = no${n};`); }
    });
    const scaled = columns.filter((c) => c.isNumber && c.places).map((c) => `// ${c.name}は、${10 ** c.places} 倍した整数で持つ。`);
    return [...scaled, `public record Row(${columns.map((c, i) => `${type(c)} ${names[i]}`).join(", ")});`, "", "public sealed class RowContext : ContextModel<Row>", "{", ...fields.map((x) => `    ${x}`), "", "    public RowContext()", "    {", ...ctor.map((x) => `        ${x}`), "    }", "",
      "    public override Row Code<TCoder>(ref TCoder c, Row v)", "    {", ...body.map((x) => `        ${x}`), ...after.map((x) => `        ${x}`), `        return TCoder.IsDecoding ? new Row(${local.join(", ")}) : v;`, "    }", "}"].join("\n");
  }
  return { parse, analyze, waysOf, hintsOf, measure, choose, plain, csharp, toInt, MAX_ROWS };
})();
