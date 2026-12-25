// 説明で使う売上データと、その書き方。examples/QuickStart.cs、SmallMessages.cs と同じデータ、同じ書き方。
globalThis.Sales = (() => {
  "use strict";
  const { Model, List, NetRandom } = globalThis.ContextCodec;
  const countries = ["日本", "アメリカ", "ドイツ"], currencies = ["円", "ドル", "ユーロ"];

  function make(count, seed = 1) {
    const items = ["りんご", "バナナ", "さくらんぼ", "ぶどう", "メロン"], prices = [120, 80, 600, 450, 2800];
    const random = new NetRandom(seed), sales = [];
    let country = 0;
    for (let i = 0; i < count; i++) {
      if (random.next(5) === 0) country = random.next(3);
      const k = random.next(items.length);
      if (random.next(20) === 0) prices[k] += random.next(-5, 6);
      sales.push({ id: 1000 + i, country, currency: country, item: items[k], price: prices[k] });
    }
    return sales;
  }

  /** 使うヒントを選べる、売上 1 件の書き方。onField に、これから書く項目の名前を渡す。 */
  class SaleModel {
    constructor(hints = {}, onField = () => {}) {
      const m = this.model = new Model();
      this.hints = hints; this.onField = onField;
      this.id = m.integer(); this.country = m.symbols(3, 4); this.currency = m.symbols(3, 3); this.item = m.text(); this.price = m.integer(2);
      this.prevId = m.keep(0); this.prevCountry = m.keep(3); this.lastPrice = m.keepMap();
    }
    reset() { this.model.reset(); }
    code(c, v) {
      const h = this.hints;
      this.onField("id");
      const id = h.id ? this.prevId.value + this.id.codeSigned(c, v.id - this.prevId.value) : this.id.code(c, v.id);
      this.onField("country");
      const country = this.country.code(c, v.country, h.country ? this.prevCountry.value : 0);
      this.onField("currency");
      const currency = this.currency.code(c, v.currency, h.currency ? (h.mistake ? v.country : country) : 0);
      this.onField("item");
      const item = this.item.code(c, v.item);
      this.onField("price");
      const known = this.lastPrice.has(item), last = this.lastPrice.get(item) ?? 0;
      const price = h.price ? last + this.price.codeSigned(c, v.price - last, known ? 1 : 0) : this.price.code(c, v.price);
      this.prevId.value = id; this.prevCountry.value = country; this.lastPrice.set(item, price);
      return { id, country, currency, item, price };
    }
  }
  const blank = { id: 0, country: 0, currency: 0, item: "", price: 0 };
  const all = { id: true, country: true, currency: true, price: true };

  /** 書いた大きさと、項目ごとの費用(ビット)。 */
  function measure(sales, hints) {
    let field = "count", at = -1;
    const fields = { count: 0, id: 0, country: 0, currency: 0, item: 0, price: 0 }, records = sales.map(() => ({}));
    const list = new List(new SaleModel(hints, (name) => { field = name; if (name === "id") at++; }));
    const bytes = list.encode(sales, (s) => { fields[field] += s.cost; if (at >= 0) records[at][field] = (records[at][field] ?? 0) + s.cost; });
    return { bytes, fields, records };
  }

  function makeReadings(count, seed) {
    const random = new NetRandom(seed), now = Array.from({ length: 10 }, (_, i) => 180 + 5 * i), out = [];
    for (let i = 0; i < count; i++) { const s = i % 10; now[s] += random.next(-1, 2); out.push({ sensor: s, temperature: now[s] }); }
    return out;
  }
  class ReadingModel {
    constructor() {
      const m = this.model = new Model();
      this.sensor = m.symbols(10, 11); this.temperature = m.integer(2); this.previous = m.keep(10); this.last = m.keepMap();
    }
    reset() { this.model.reset(); }
    code(c, v) {
      const sensor = this.sensor.code(c, v.sensor, this.previous.value);
      const known = this.last.has(sensor), last = this.last.get(sensor) ?? 0;
      const temperature = last + this.temperature.codeSigned(c, v.temperature - last, known ? 1 : 0);
      this.previous.value = sensor; this.last.set(sensor, temperature);
      return { sensor, temperature };
    }
  }

  return { make, SaleModel, blank, all, measure, countries, currencies, makeReadings, ReadingModel, emptyReading: { sensor: 0, temperature: 0 } };
})();
