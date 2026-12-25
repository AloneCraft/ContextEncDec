// 「数件だけのデータを縮める」の図の動き。examples/SmallMessages.cs と同じデータと書き方を使う。
(() => {
  "use strict";
  const { part, num, el, choices } = window.GuideKit;
  const { bars, verdict, quiz, bitText } = window.LessonKit;
  const { List, NetRandom, chances } = window.ContextCodec;
  const { makeReadings, ReadingModel, emptyReading } = window.Sales;
  const figure = (id) => document.getElementById(id);
  const one = (x) => `${x.toFixed(1)} バイト`, blank = emptyReading, tests = 200;

  const make = (count, samples) => { const list = new List(new ReadingModel()); if (samples) list.train(Array.from({ length: samples }, (_, i) => makeReadings(count, 1000 + i))); return list; };
  const mean = (list, messages) => messages.reduce((a, m) => a + list.encode(m).length, 0) / messages.length;
  const cache = new Map();
  const sizes = (count, samples) => {
    const key = `${count}/${samples}`;
    if (!cache.has(key)) cache.set(key, mean(make(count, samples), Array.from({ length: tests }, (_, i) => makeReadings(count, i))));
    return cache.get(key);
  };

  // 1. 大きさ
  {
    const fig = figure("fig-size"), counts = [1, 3, 5, 10, 20], samples = [0, 3, 30, 500];
    let n = 2, s = 3;
    const render = () => {
      const plain = sizes(counts[n], 0), now = sizes(counts[n], samples[s]), raw = 4 + 8 * counts[n];
      bars(part(fig, "bars"), [["MemoryPack のまま", raw, `${raw} バイト`, false], ["練習なし", plain, one(plain), s === 0], ...(s ? [[`見本 ${samples[s]} 通で練習`, now, one(now), true]] : [])]);
      part(fig, "detail").textContent = s === 0 ? "見本を選ぶと、練習した後の大きさが出ます。" : `練習なしより ${Math.round(100 * (1 - now / plain))}% 小さくなりました。`;
    };
    choices(part(fig, "count"), counts.map((c) => `${c} 件`), (i) => { n = i; render(); }, 2);
    choices(part(fig, "samples"), samples.map((c) => (c ? `${c} 通` : "練習なし")), (i) => { s = i; render(); }, 3);
  }

  const trained = make(5, 500);
  // 2. 出発点の表
  {
    const fig = figure("fig-start"), range = part(fig, "range"), plain = make(5, 0);
    const render = () => {
      const from = Number(range.value), name = (i) => `${i + 1} 番`, show = (host, list) => { list.reset(); const p = chances(list.item.sensor.table(from), 10); bars(host, p.map((v, i) => [name(i), v, `${Math.round(100 * v)}%`, v === Math.max(...p) && v > 0.2]), 1); return p; };
      part(fig, "value").textContent = from === 10 ? "なし(先頭)" : name(from);
      show(part(fig, "plain"), plain);
      const p = show(part(fig, "trained"), trained), best = p.indexOf(Math.max(...p));
      part(fig, "detail").textContent = p[best] < 0.2 ? "1 通は 5 件までなので、6 番以降から始まる続きは見本に出てきません。知らないことは、練習なしと同じです。" : `${from === 10 ? "1 通の最初" : `${name(from)}の次`}は${name(best)}。練習しておけば、1 件目から ${bitText(-Math.log2(p[best]))}で書けます。`;
    };
    range.addEventListener("input", render);
    render();
  }

  // 3. 見本と違う本番
  {
    const fig = figure("fig-wrong"), plain = make(5, 0);
    const remake = (change) => Array.from({ length: tests }, (_, i) => { const r = new NetRandom(9000 + i); return makeReadings(5, i).map((x, k) => change(x, k, r)); });
    const kinds = [
      ["見本と同じ傾向", (x) => x, true, "よく縮みます", "練習で覚えたことが、そのまま当たります。"],
      ["温度が大きく違う", (x, k, r) => ({ ...x, temperature: x.temperature + r.next(-150, 800) }), false, "効果が小さくなります", "温度計の順番は当たりますが、温度の予想が外れます。"],
      ["温度計の順番が違う", (x, k, r) => ({ ...x, sensor: r.next(10) }), false, "ほとんど得になりません", "「次は 2 番」と強く予想して、外れるからです。温度の予想で得をしても、順番の外れで消えます。"],
      ["どちらも違う", (x, k, r) => ({ sensor: r.next(10), temperature: r.next(60000) }), false, "練習なしより、大きくなりました", "強い予想が外れ続けるからです。見本と違うデータには、練習しないほうがよいです。"]
    ];
    choices(part(fig, "choices"), kinds.map((k) => k[0]), (i) => {
      const messages = remake(kinds[i][1]), a = mean(plain, messages), b = mean(trained, messages);
      bars(part(fig, "bars"), [["練習なし", a, one(a), false], ["練習あり", b, one(b), true]], 20);
      verdict(fig, ...kinds[i].slice(2));
    });
  }

  // 4. 読み込み忘れ
  {
    const fig = figure("fig-quiz"), message = makeReadings(5, 3), bytes = trained.encode(message), show = (list) => list.map((x) => `${x.sensor + 1} 番 ${(x.temperature / 10).toFixed(1)}℃`).join("、");
    let result;
    try { const back = make(5, 0).decode(bytes, blank, null); result = `「${show(message)}」と書いたのに、「${back.length > 6 ? `${show(back.slice(0, 6))}… (全部で ${num(back.length)} 件)` : show(back)}」と読めました。`; } catch (e) { result = `「${show(message)}」と書いたデータは、読めませんでした。(${e.message})`; }
    const items = [["少し大きくなるだけ", false, "いいえ、読めません"], ["読めないか、違う値になる", true, "そのとおりです"], ["ひとりでに直る", false, "いいえ、直りません"]];
    quiz(part(fig, "choices"), items.map((x) => x[0]), (i) => {
      if (i >= 0) verdict(fig, items[i][1], items[i][2], `${result}表が違うと、予想も違うからです。`);
      part(fig, "bars").replaceChildren();
    });
  }
})();
