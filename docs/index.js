// 製品ページの図と見本。見本のコードと出力は、examples の .cs から読む。
(() => {
  "use strict";
  const { part, num, el, choices } = window.GuideKit;

  {
    // JSON と ContextEncDec は examples/QuickStart.cs の出力。MemoryPack は、同じデータを 1.22.0 で書いた大きさ。
    const sizes = [["JSON", 69175], ["MemoryPack", 29174], ["ContextEncDec", 500]];
    part(document.getElementById("fig-top-size"), "bars").replaceChildren(...sizes.map(([name, bytes]) =>
      el("div", { class: "bar-row" },
        el("div", { class: "bar-label" }, el("span", {}, name), el("span", {}, `${num(bytes)} バイト`)),
        el("div", { class: "bar-track" }, el("div", { class: name === "ContextEncDec" ? "bar" : "bar is-before", style: `width:${100 * bytes / sizes[0][1]}%` })))));
  }

  const fig = document.getElementById("fig-examples");
  const examples = [
    ["まず動かす", "QuickStart"],
    ["MemoryPack の中で使う", "MemoryPackMember"],
    ["ファイルに保存する", "SaveToStream"],
    ["数件のデータを小さくする", "SmallMessages"]
  ];
  let picked = "";
  choices(part(fig, "choices"), examples.map((x) => x[0]), async (i) => {
    const name = picked = examples[i][1];
    const file = `docs/examples/${name}.cs`;
    part(fig, "command").textContent = `dotnet run -c Release --file ${file}`;
    let code, output;
    try {
      const response = await fetch(`examples/${name}.cs`);
      if (!response.ok) throw new Error(String(response.status));
      [code, output] = (await response.text()).replaceAll("\r\n", "\n").split("\n/* 出力\n");
      output = output.replace(/\n\*\/\s*$/, "");
    } catch {
      code = output = `読み込めませんでした。リポジトリの ${file} を見てください。`;
    }
    if (picked !== name) return;               // 読み込む間に、別の見本が選ばれた
    part(fig, "code").textContent = code;
    part(fig, "output").textContent = output;
  });
})();
