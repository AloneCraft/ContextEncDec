// 「図で分かる ContextEncDec」の図の動き。
(() => {
  "use strict";
  const { part, num, el, choices, stepper, statusMap } = window.GuideKit;
  const figure = (id) => document.getElementById(id);

  /** 棒の一覧。rows は [名前, 値, 表示する文字, 目立たせるか]。いちばん長い値を 100% にする。 */
  function bars(fig, rows, max = Math.max(...rows.map((r) => r[1]))) {
    part(fig, "bars").replaceChildren(...rows.map(([name, value, text, main]) =>
      el("div", { class: "bar-row" },
        el("div", { class: "bar-label" }, el("span", {}, name), el("span", {}, text)),
        el("div", { class: "bar-track" }, el("div", { class: main ? "bar" : "bar is-before", style: `width:${100 * value / max}%` })))));
  }
  const bytes = (name, value, main = true) => [name, value, `${num(value)} バイト`, main];

  function verdict(fig, good, title, text) {
    const box = part(fig, "verdict");
    box.className = `verdict ${good ? "is-good" : "is-bad"}`;
    box.replaceChildren(el("b", {}, title), text);
  }

  // 1. ヒントを足す(やさしい説明書の 4 章と同じ順番と値)
  {
    const steps = [
      ["MemoryPack のまま", 29174, "まず、MemoryPack でそのまま書きます。1 件は約 29 バイトです。", "MemoryPackSerializer.Serialize(sales)"],
      ["ヒントなし", 2556, "項目ごとに、出やすい値を覚えながら書きます。", "_currency.Code(ref c, (int)v.Currency)"],
      ["通貨 ← 国", 2369, "通貨のヒントに、同じ売上の国を使います。", "_currency.Code(ref c, (int)v.Currency, context: (int)country)"],
      ["番号 ← 前との差", 1389, "番号は 1 ずつ増えるので、前の番号との差を書きます。", "_id.CodeSigned(ref c, v.Id - _prevId.Value)"],
      ["国 ← 前の国", 1291, "同じ国が続きやすいので、1 つ前の売上の国をヒントにします。", "_country.Code(ref c, (int)v.Country, context: _prevCountry.Value)"],
      ["価格 ← 同じ商品の前回", 500, "同じ商品の、前回の価格との差を書きます。1 件は 0.5 バイトになりました。", "_price.CodeSigned(ref c, v.Price - last, context: known ? 1 : 0)"]
    ];
    const fig = figure("fig-hints");
    stepper(fig, steps.length, (at) => {
      part(fig, "explain").textContent = steps[at][2];
      part(fig, "code").textContent = steps[at][3];
      bars(fig, steps.slice(0, at + 1).map(([name, value], i) => bytes(name, value, i === at)), steps[0][1]);
    });
  }

  // 3-1. ヒントあり・なし。出た回数を覚える予想表で、−log2(確率) を足す。
  {
    const count = 1000, kinds = 3;
    /** 毎回同じ並びになる乱数。 */
    const random = (seed) => () => {
      seed = seed + 0x6D2B79F5 | 0;
      let t = Math.imul(seed ^ seed >>> 15, 1 | seed);
      t = t + Math.imul(t ^ t >>> 7, 61 | t) ^ t;
      return ((t ^ t >>> 14) >>> 0) / 4294967296;
    };
    const guess = (contexts) => {
      const tables = Array.from({ length: contexts }, () => Array(kinds).fill(1 / kinds));
      let bits = 0;
      return {
        add(context, value) {
          const table = tables[context], total = table.reduce((a, b) => a + b);
          bits -= Math.log2(table[value] / total);
          table[value]++;
        },
        bytes: () => Math.max(1, Math.ceil(bits / 8))
      };
    };
    const fig = figure("fig-guess"), range = part(fig, "range");
    const render = () => {
      const wrong = range.value / 100, next = random(1), without = guess(1), withHint = guess(kinds);
      for (let i = 0; i < count; i++) {
        const country = Math.floor(next() * kinds), differs = next() < wrong, other = 1 + Math.floor(next() * (kinds - 1));
        const currency = differs ? (country + other) % kinds : country;
        without.add(0, currency);
        withHint.add(country, currency);
      }
      const a = without.bytes(), b = withHint.bytes();
      part(fig, "value").textContent = `${range.value}%`;
      range.setAttribute("aria-valuetext", `${range.value}%`);
      bars(fig, [bytes("1 件を 1 バイトで書く", count, false), bytes("ヒントなしで予想する", a, false), bytes("国をヒントにして予想する", b)], count);
      part(fig, "detail").textContent = b < a * 0.5 ? "国がわかれば、通貨はほとんど当たります。"
        : b < a * 0.97 ? "合わない売上が増えるほど、ヒントの効き目は小さくなります。"
        : "国と通貨に関係がなくなると、ヒントを足しても小さくなりません。";
    };
    range.addEventListener("input", render);
    render();
  }

  // 3-2. ヒントに使えるか
  {
    const items = [
      ["同じ売上の国", true, "国は、通貨より先に書きます。読む側も、もう読み終わっています。"],
      ["1 つ前の売上の通貨", true, "前の売上は、読む側も読み終わっています。"],
      ["同じ売上の価格", false, "この例では、価格は通貨より後に書きます。読む側は、まだ知りません。先に書く順番に変えれば使えます。"],
      ["今の時刻", false, "書くときと読むときで変わります。読む側は、書いたときの時刻を知りません。"]
    ];
    const fig = figure("fig-usable");
    choices(part(fig, "choices"), items.map((x) => x[0]), (i) => verdict(fig, items[i][1], items[i][1] ? "使えます" : "使えません", items[i][2]));
  }

  // 4-1. v の値を使う間違い
  {
    const ways = [
      { name: "正しい書き方", code: "context: (int)country      // Code が返した値", read: ["US(読み取った値)", "US の表"], good: true, title: "読めます", text: "書くときも読むときも、同じ US の表を使います。" },
      { name: "間違った書き方", code: "context: (int)v.Country    // 渡された値", read: ["JP(v は空の見本なので、最初の値)", "JP の表"], good: false, title: "正しく読めません", text: "読むときの v には、まだ何も入っていません。書いたときと違う表を使ってしまいます。" }
    ];
    const fig = figure("fig-mistake");
    choices(part(fig, "choices"), ways.map((w) => w.name), (i) => {
      const way = ways[i];
      part(fig, "code").textContent = way.code;
      part(fig, "rows").replaceChildren(...[["書く", "US", "US の表"], ["読む", ...way.read]].map((row) => el("tr", {}, ...row.map((t) => el("td", {}, t)))));
      verdict(fig, way.good, way.title, way.text);
    });
  }

  // 4-2、4-3. 見本の出力(examples/SmallMessages.cs、SaveToStream.cs)
  bars(figure("fig-prior"), [["練習なし", 9.7, "9.7 バイト", false], ["練習あり", 4.7, "4.7 バイト", true]]);
  bars(figure("fig-block"), [bytes("1,000 件ずつ", 271), bytes("250 件ずつ", 309), bytes("10 件ずつ", 1544)]);

  // 5. 版の番号
  {
    const items = [
      ["番号を増やし、古いモデルも残す", true, "読めます", "データに書かれた番号を見て、古いモデルが自動で選ばれます。"],
      ["番号を増やし、古いモデルを消す", false, "例外になります", "「計画のデータを読むモデルがありません」と知らせます。古いモデルを戻せば読めます。"],
      ["番号を増やし忘れる", false, "エラーも出ずに、違う値になることがあります", "いちばん危ない間違いです。古いデータを保存しておき、試験のたびに読んで確かめてください。"]
    ];
    const fig = figure("fig-change");
    choices(part(fig, "choices"), items.map((x) => x[0]), (i) => verdict(fig, ...items[i].slice(1)));
  }

  // 6-1. 実データ(仕様書 14.1 節)
  {
    const rows = [
      ["20 件", 4062, 480, 459, 376],
      ["200 件", 41176, 2823, 3157, 1988],
      ["46,975 件", 7997046, 304209, 392583, 246063]
    ];
    const fig = figure("fig-real");
    choices(part(fig, "choices"), rows.map((r) => r[0]), (i) => {
      const [, plain, brotli, text, repeats] = rows[i];
      bars(fig, [bytes("MemoryPack のまま", plain, false), bytes("MemoryPack の後に Brotli(いちばん縮む設定)", brotli, false), bytes("ContextEncDec", text), bytes("ContextEncDec(くり返しも予想)", repeats)]);
      part(fig, "detail").textContent = text > brotli ? "ふつうの設定では、Brotli に負けています。くり返しも予想すると、いちばん小さくなります。" : "この件数では、どちらの設定でも Brotli より小さくなりました。";
    }, 2);
  }

  // 6-2. 時間(仕様書 14.2 節)
  bars(figure("fig-time"), [
    ["MemoryPack だけ", 0.04, "約 0.03〜0.04 マイクロ秒", false],
    ["ContextEncDec(たくさん続けて書く)", 0.51, "約 0.4〜0.5 マイクロ秒", true],
    ["ContextEncDec(1 件だけ書く)", 0.99, "約 0.7〜1 マイクロ秒", true]
  ]);

  // 7. 立ち位置
  statusMap(figure("fig-map"), [
    ["done", ".NET 9・10・11(Windows)", "3 つの版で、同じ試験がすべて通っています。"],
    ["done", "MemoryPack、ApexPack、Stream", "組み込んで書き、元に戻ることを試験しています。"],
    ["done", "書くときの追加のメモリ", "MemoryPack や ApexPack の中では、2 回目から 0 バイトです。"],
    ["untested", "Linux、macOS、Arm64", "この版の試験をすべて動かしたのは、Windows の x64 だけです。"],
    ["untested", "NativeAOT", "先に機械語へ変えて配る方法です。MemoryPack だけでも異常終了する場合がありました。使う前に、実際の型で試してください。"],
    ["untested", "空いたパソコンでの速さ", "今の数字は、試作を忙しいパソコンで測った目安です。"],
    ["done", "パッケージの配布", "版 0.1.0 を nuget.org で配っています。ApexPack につなぐ部品だけは、GitHub のリリースにあります。"],
    ["no", "Unity", ".NET 9 以降だけで動きます。"],
    ["no", "ヒントを自動で見つけること", "どのヒントが効くかは、自分で選んで測ります。"],
    ["no", "ファイルをそのまま縮めること", "XML やソースコードには、Brotli などを使ってください。"]
  ]);
})();
