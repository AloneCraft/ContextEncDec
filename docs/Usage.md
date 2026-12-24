# ContextEncDec の使い方

文脈に応じて縮める書き方と、MemoryPack・ApexPack・Stream への組み込み方をまとめる。
はじめて読む人は、先に [やさしい説明書](Guide.md) を読むとよい。仕組みと決まりごとは [仕様書](Specification.md) にある。

> **状態**: ライブラリはまだ実装していない。
> **[確認済み]** の付いたコードは、試作(.NET 10)でそのままビルドして動かした。
> **[設計]** の付いたものは、これから作る部分の案で、まだ動かない。

## 1. 文脈とは

文脈とは、**次の値を予想するための手がかり**のこと。
「国が日本なら、通貨はほぼ円」とわかっていれば、通貨はほとんど 0 ビットで書ける。

手がかりにできるのは、**読む側もその時点でもう知っている値**だけである。

| 手がかり | 例 | 書き方(4.2 節) |
| --- | --- | --- |
| 同じレコードで先に書いた項目 | 国 → 通貨 | `context: (int)country` |
| 直前のレコードの同じ項目 | 前の国 → 今の国 | `context: _prevCountry.Value` |
| 直前のレコードとの差 | 連番、時刻 | `v.Id - _prevId.Value` を書く |
| 同じ種類の前回の値 | 同じ商品の前回価格 | `KeepMap` に覚えて差を書く |
| 文字列の並び | 直前の文字、前に出た文字列 | `Text()` が自動で使う |

効き目の例(人工の売上データ 1,000 件):

| 方式 | 大きさ |
| --- | --- |
| MemoryPack のまま | 29,174 バイト |
| 文脈なしで符号化 | 2,556 バイト |
| 文脈ありで符号化 | 500 バイト |

項目どうしの関係が強いデータなので、よく縮む。実データでの値は [仕様書 15 章](Specification.md#15-性能) を参照。

## 2. 4 つの使い方

| 使い方 | 向いている場面 | 状態 |
| --- | --- | --- |
| A. 属性だけ付ける | 普通はこれ。文脈は、属性で指定するか、道具で見本から決める | [設計] |
| B. 文脈を手で書く | 関係をよく知っていて、細かく決めたい | [確認済み] |
| C. 符号化器を直接使う | 独自の形式を作る | [確認済み] |
| D. ファイルを形式ごとに縮める | XML、C#、x86 などのファイルをそのまま縮める | [設計] |

A が作るコードは B と同じ形になる。B を読めば、A の中身もわかる。
ただし A には、定義にない `enum` の値なども書ける逃げ道が既定で付く。そのため、バイト列は手書きの B と同じにならない。

## 3. A: 属性だけ付ける [設計]

```csharp
[ContextCodable]
public partial record Sale
{
    public int Id { get; set; }
    public Country Country { get; set; }
    public Currency Currency { get; set; }
    public string Item { get; set; } = "";
    public int Price { get; set; }
}
```

これで `SaleContext` が作られる。使い方は B とまったく同じ。
**この段階では、項目どうしの手がかりはまだ付かない。** 大きさは「文脈なし」に近い。次の 2 つのどちらかで手がかりを足す。

```csharp
var context = new ListContext<Sale, SaleContext>();
byte[] bytes = ContextCoder.Encode(sales, context);
List<Sale> back = ContextCoder.Decode(bytes, context);
```

### 手がかりを指定する

関係を知っている項目には、属性で書ける。知らなければ、次の「自動で見つける」を使う。

```csharp
[ContextCodable]
public partial record Sale
{
    [Delta]                          public int Id { get; set; }            // 直前との差
    [DependsOnPrevious]              public Country Country { get; set; }   // 前の国
    [DependsOn(nameof(Country))]     public Currency Currency { get; set; } // 国
                                     public string Item { get; set; } = "";
    [Delta(Per = nameof(Item))]      public int Price { get; set; }         // 同じ商品の前回価格との差
}
```

### 手がかりを自動で見つける

`ctxenc` という道具が、見本データから手がかりを探す。結果は計画ファイル(`Sale.ctxplan.json`)になる。
計画ファイルはリポジトリに入れて固定する。

```powershell
ctxenc init --type Demo.Sale --assembly bin/Debug/net10.0/App.dll --out Sale.ctxplan.json
```

```powershell
ctxenc learn Sale.ctxplan.json --samples sales.jsonl
```

XSD があれば、値の範囲や選択肢をそこから読み取る。C# の型は作らないので、先に用意しておく。

```powershell
ctxenc init --xsd order.xsd --element order --type Demo.Order --assembly bin/Debug/net10.0/App.dll --out Order.ctxplan.json
```

AI の案を試すこともできる。AI に渡すのは統計だけで、データの中身は渡さない。
案を採用するかは、AI ではなく**実際に縮んだかどうか**で決まる。

```powershell
ctxenc stats Sale.ctxplan.json --samples sales.jsonl --out stats-for-ai.json
```

```powershell
ctxenc try Sale.ctxplan.json --proposals proposals.json --samples sales.jsonl
```

## 4. B: 文脈を手で書く [確認済み]

`ContextModel<T>` を継承して、`Code` を 1 つ書く。**符号化と復号を同じ関数で書く**のが特徴である。
別々に書くと手順がずれやすく、ずれると読めなくなるためである。

### 4.1 完成形

縮める型を用意する。この型に属性は要らない。

```csharp
using ContextEncDec;

public enum Country : byte { JP, US, DE }
public enum Currency : byte { JPY, USD, EUR }

public record Sale
{
    public int Id { get; set; }
    public Country Country { get; set; }
    public Currency Currency { get; set; }
    public string Item { get; set; } = "";
    public int Price { get; set; }
}
```

この型の「書き方」を、別のクラスに書く。

```csharp
public sealed class SaleContext : ContextModel<Sale>
{
    // ① 項目ごとの表
    private readonly IntModel _id, _price;
    private readonly SymbolModel _country, _currency;
    private readonly TextModel _item;

    // ② 次のレコードへ持ち越す値
    private readonly Kept<int> _prevId, _prevCountry;
    private readonly KeptMap<string, int> _lastPrice;
    private const int None = 3;                     // 直前のレコードがないことを表す番号

    public SaleContext()
    {
        _id       = Integer();
        _country  = Symbols(3, contexts: 4);        // 直前のレコードの国 3 通り + 直前なし
        _currency = Symbols(3, contexts: 3);        // 同じレコードの国 3 通り
        _item     = Text();
        _price    = Integer(contexts: 2);           // 前回価格を知っているかどうかで 2 通り

        _prevId      = Keep(0);                     // かっこの中は、1 通の最初の値
        _prevCountry = Keep(None);
        _lastPrice   = KeepMap<string, int>();
    }

    // ③ 符号化と復号
    public override Sale Code<TCoder>(ref TCoder c, Sale v)
    {
        // 直前のレコードとの差
        int id = _prevId.Value + (int)_id.CodeSigned(ref c, v.Id - _prevId.Value);

        // 直前のレコードの同じ項目
        var country = (Country)_country.Code(ref c, (int)v.Country, context: _prevCountry.Value);

        // 同じレコードで先に書いた項目(v.Country ではなく country を使う)
        var currency = (Currency)_currency.Code(ref c, (int)v.Currency, context: (int)country);

        // 文字列は「前に出たか」「直前の文字」を自動で手がかりにする
        string item = _item.Code(ref c, v.Item);

        // 同じ商品の前回価格との差
        bool known = _lastPrice.TryGet(item, out int last);
        int price = last + (int)_price.CodeSigned(ref c, v.Price - last, context: known ? 1 : 0);

        // 次のレコードのために覚える(v ではなく、返ってきた値を覚える)
        _prevId.Value = id; _prevCountry.Value = (int)country; _lastPrice.Set(item, price);

        return TCoder.IsDecoding
            ? new Sale { Id = id, Country = country, Currency = currency, Item = item, Price = price }
            : v;
    }
}
```

使うときは次のように書く。

```csharp
var context = new ListContext<Sale, SaleContext>();
byte[] bytes = ContextCoder.Encode(sales, context);
List<Sale> back = ContextCoder.Decode(bytes, context);
```

### 4.2 1 つの関数で両方できる理由

`Code(ref c, 値, context)` は、向きによって次のように動く。

| | 渡した値 | 返す値 |
| --- | --- | --- |
| 符号化のとき | 書き込む | 渡した値をそのまま返す |
| 復号のとき | **無視する** | 読み取った値を返す |

そのため、返ってきた `country` や `item` は、どちらの向きでも同じ正しい値になる。
復号のときの `v` は、中身が空の見本である。`v` の値は使われない。

例として、国が `US` のときの通貨の行を追うと次のようになる。

| | `v.Country` | `country` | 手がかりに使う番号 |
| --- | --- | --- | --- |
| 符号化 | US | US | US → 一致 |
| 復号 | 空の見本なので JP(0) | US(読み取った値) | US → 一致 |

`context: (int)v.Country` と書いてしまうと、復号のときだけ JP の表を引き、正しく読めない。

### 4.3 守ること

1. **文脈、差の基準、覚える値は、`Code` が返した値だけで決める。** `v` を使わない。
2. **次のレコードへ持ち越す値は、`Keep` か `KeepMap` で宣言する。** 1 通ごとに自動で初期値へ戻る。普通のフィールドに置くと、戻し忘れで読めなくなる。配列や `List` を覚えたときは、中身を書き換えず、新しいものに差し替える。
3. **書く順番を、値によって変えるときも、返した値で分岐する。**
4. **`contexts` で決めた数より小さい番号を渡す。** 負の数も渡さない。範囲外なら例外になる。
5. **復号のとき、`v` の参照型メンバーは `null` である。** `v.Items.Count` のように中へ入る前に、`TCoder.IsDecoding` を見る。`T` が抽象クラスやインターフェースなら、`v` 自体が `null` になる。
6. **負になり得る値は `CodeSigned` で書く。** `Code` でも読み戻せるが、とても大きくなる。
7. **乱数、現在時刻、`GetHashCode()`、浮動小数の計算を文脈に使わない。** 環境で変わる値だと、別の PC や、起動し直したアプリで読めない。
8. **中身を変えたら `Plan` の番号を増やす。** `Child` で登録した子を変えたときも、親の番号を増やす。4.6 節に書く。

### 4.4 書き間違いを見つける

試験で必ず `Verify` を呼ぶ。最後の引数には、値が等しいかを調べる関数を渡す。

```csharp
ContextCoder.Verify(sales, context, (a, b) => a.SequenceEqual(b));
```

`Verify` は、次のことを調べる。

| 調べること | 見つかる間違い |
| --- | --- |
| 書くときと読むときで、使った表の番号の並びが同じか | `v` の値を文脈に使った |
| 続けて 2 回書いて、同じ結果になるか | 持ち越す値が初期値に戻っていない |
| 読み戻した値が元と等しいか | 項目の書き忘れ、差の基準や覚える値に `v` を使った |
| 復号のとき、`v` の中へ触っていないか | `TCoder.IsDecoding` を見ずに `v.Items.Count` などを読んだ |

間違いがあると、次のように知らせる。

```text
符号化と復号で、4 回目に使う表が違います。文脈は Code が返した値だけで決めてください。
```

- **データは数十件以上にする。** 学習が進む前は、どの文脈の表も同じ中身なので、番号を間違えていても偶然読めてしまう。既定値(0 や先頭の選択肢)でない値も混ぜる。
- **`SequenceEqual` で比べられるのは、要素が `record` や数値の場合である。** 普通の `class` は同じ実体かどうかを比べるので、正しくても不合格になる。その場合は、JSON にして比べるとよい。

```csharp
// using System.Text.Json;
ContextCoder.Verify(sales, context, (a, b) => JsonSerializer.Serialize(a) == JsonSerializer.Serialize(b));
```

**`Verify` で見つからないもの**もある。4.3 節の 6、7、8 と、`Reserve` の呼び忘れである。
7 と 8 は、バイト列をファイルに保存しておき、毎回の試験で、起動し直したアプリから読んで確かめる。

### 4.5 場面別の書き方

コードの上半分はコンストラクターに、下半分は `Code` の中に書く。

**null があり得る値** — 有無を先に書く。

```csharp
_hasDiscount = Flag(contexts: 3);          // kind の 3 通り
_discount    = Integer(contexts: 16);      // digits の 16 通り(下の「大きい数」)
// …
bool has = _hasDiscount.Code(ref c, v.Discount is not null, (int)kind);
int? discount = has ? (int)_discount.Code(ref c, (ulong)v.Discount.GetValueOrDefault(), digits) : null;
```

文字列だけは、`Code` の代わりに `CodeOrNull` を呼べばよい。

**2 つの手がかりを組み合わせる** — 掛けて足して、1 つの番号にする。

```csharp
_country = Symbols(3, contexts: 3 * 4);    // kind の 3 通り × 直前の国(なしを含む)4 通り
// …
var country = (Country)_country.Code(ref c, (int)v.Country, (int)kind * 4 + _prevCountry.Value);
```

**大きい数を手がかりにする** — けた数に丸める。そのまま使うと表が増えすぎ、学習が追いつかない。

```csharp
// using System.Numerics;
int digits = Math.Min(BitOperations.Log2((uint)amount + 1), 15);   // 0〜15 の 16 通り
```

**配列** — 件数、要素の順に書く。

```csharp
_count  = Integer();
_sample = Integer(contexts: 4);            // 0、1、2、3 番目以降の 4 通り
// …
long n = (long)_count.Code(ref c, TCoder.IsDecoding ? 0 : (ulong)v.Samples.Length);
c.Reserve(n, sizeof(int));                 // 件数と 1 件の大きさを申告する。大きすぎれば例外
var read = new List<int>();
int prev = 0;
for (int i = 0; i < n; i++)
{
    int x = prev + (int)_sample.CodeSigned(ref c, TCoder.IsDecoding ? 0 : v.Samples[i] - prev, context: Math.Min(i, 3));
    if (TCoder.IsDecoding) read.Add(x);
    prev = x;
}
int[] samples = TCoder.IsDecoding ? read.ToArray() : v.Samples;
```

復号で `new int[n]` と一度に確保しないのは、壊れた入力に備えるためである。件数が壊れて大きな数になっていると、たった 5 バイトの入力で 256 MiB を確保してしまう。読めた分だけ `List` に足せば、データが尽きた所で例外になる。

**入れ子の型** — 子のモデルを `Child` で登録する。初期化が子にも届く。同じモデルを 2 つの項目で使うときも、`Child` は 1 回だけ呼び、`Code` を 2 回呼ぶ。

```csharp
_to = Child(new AddressContext());
// …
Address to = _to.Code(ref c, TCoder.IsDecoding ? ContextCoder.Blank<Address>() : v.To);
```

**自分自身を含む型(木など)** — `Child` は使わず、`Nested` で自分を呼ぶ。深さが 64 を超えると例外になる。

```csharp
int n = (int)_count.Code(ref c, TCoder.IsDecoding ? 0 : (ulong)v.Children.Count);
c.Reserve(n, 8 + ContextCoder.ObjectBytes<Node>());
var children = TCoder.IsDecoding ? [] : v.Children;
for (int i = 0; i < n; i++)
{
    Node child = Nested(ref c, this, TCoder.IsDecoding ? ContextCoder.Blank<Node>() : children[i]);
    if (TCoder.IsDecoding) children.Add(child);
}
```

**長い文字列やパス** — 前に出た並びとの一致を予想させる。

```csharp
_path = Text(repeats: true);
```

**`record`、`init`、`required` の型** — 最後に 1 回だけ組み立てるので、そのまま使える。

```csharp
return TCoder.IsDecoding ? new Address(city, zip) : v;
```

**そのほかの型**

| 型 | 書き方 |
| --- | --- |
| 一覧のメンバー | `Child(new ListContext<Address, AddressContext>())` を登録し、`_list.Code(ref c, v.List)` と書く |
| `DateTime` | `Kind` を `Symbols(3)` で、`Ticks` を直前との差で書く |
| `double` | `BitConverter.DoubleToInt64Bits` で整数に直し、`CodeSigned` で書く。直前と同じ値が多ければ、同じかどうかを先に `Flag` で書く |
| `decimal` | `decimal.GetBits` の 4 つの整数を、1 つずつ `CodeSigned` で書く |
| `Guid` | 予想できないので、4 つの `uint` に分けて `c.Raw(値, 32)` で書く |
| 辞書 | 配列と同じ。件数、`Reserve`、鍵と値の組の順に書く |

### 4.6 書き方を変えるとき

項目、順番、文脈、事前学習のどれを変えても、古いデータはそのままでは読めない。
番号を増やし、古いモデルを消さずに残す。

```csharp
public sealed class SaleContext2 : ContextModel<Sale>
{
    public override byte Plan => 2;                          // 1〜252。書かなければ 1
    public override ContextModel<Sale>? ForPlan(byte plan)   // 古いデータを読むモデル
        => plan == 1 ? new SaleContext() : null;
    // …
}
```

番号 3 を作るときは、1 と 2 の両方を返す。

```csharp
public override ContextModel<Sale>? ForPlan(byte plan)
    => plan switch { 1 => new SaleContext(), 2 => new SaleContext2(), _ => null };
```

MemoryPack、ApexPack、Stream では、データに書かれた番号を見て、古いモデルが自動で選ばれる。
`ContextCoder.Encode` の出力には番号が入らない。保存するなら、番号を自分で付ける。

- **増やし忘れに注意する。** MemoryPack と ApexPack の中では見つからず、例外なしに違う値が出ることがある。古いバイト列を保存しておき、毎回の試験で読んで確かめる。
- **書かれるのは、いちばん外側のモデルの番号だけである。** `Child` で登録した子の `Plan` と `ForPlan` は使われない。子を変えたら親の番号を増やし、親の `ForPlan` で、古い子を持つ古い親を返す。
- **一覧(`ListContext`)は、要素のモデルの番号を引き継ぐ。** 要素のモデルだけ直せばよい。事前学習を使う場合は 7 章の書き方にする。
- **別のアプリとやり取りするなら、読む側を先に配る。** 番号 1 で書き続けながら `ForPlan(2)` も返す版を、全員に配る。届いてから、番号 2 で書き始める。

### 4.7 表の選び方

| 型と宣言 | 使う値 | 文脈 1 つあたりの表の大きさ |
| --- | --- | --- |
| `FlagModel` = `Flag(contexts)` | `bool`、有無 | 4 バイト |
| `SymbolModel` = `Symbols(種類数, contexts)` | 種類が 256 以下の値、`enum`、`byte` | 16 種類以下は 32 バイト、それより多いと 544 バイト |
| `IntModel` = `Integer(contexts)` | 整数、差、件数 | 160 バイト(ほかに項目ごとに約 2 KiB) |
| `TextModel` = `Text(contexts, repeats)` | 文字列。日本語も使える | 192 バイト(ほかに項目ごとに約 140 KiB。`repeats: true` なら、さらに約 260 KiB から) |

- 実際に使うメモリは、この表の約 2 倍になる。出発点の写しも持つためである。売上の例では、`context` 1 個で約 300 KiB だった。
- `context` はスレッドごとに 1 個要る。MemoryPack と ApexPack の中では、スレッドごとに自動で作られる。
- `contexts` を増やすほどよく縮むとは限らない。1 つの文脈に来る値が少ないと、学習が終わらないうちにデータが尽きる。`Measure` で比べて決める。

```csharp
double bits = ContextCoder.Measure(sales, context);   // 書いたときの大きさ(ビット)
```

## 5. C: 符号化器を直接使う [確認済み]

符号化と復号を別々に書く例。直前の 1 バイトを手がかりにして、バイト列を書く。

```csharp
// using System.Buffers;
public static byte[] Encode(ReadOnlySpan<byte> text)
{
    var output = new ArrayBufferWriter<byte>();
    var hi = new Cdf16[256]; var lo = new Cdf16[256 * 16];
    Array.Fill(hi, Cdf16.Uniform()); Array.Fill(lo, Cdf16.Uniform());

    var e = new RangeEncoder<BufferSink<ArrayBufferWriter<byte>>>(new(ref output));
    int prev = 0;                                            // 文脈 = 直前の 1 バイト
    foreach (byte b in text)
    {
        e.Symbol(b >> 4, ref hi[prev]);                      // 上位 4 ビット
        e.Symbol(b & 15, ref lo[prev * 16 + (b >> 4)]);      // 下位 4 ビット。上位も手がかりにする
        prev = b;
    }
    e.Finish();                                              // 必ず呼ぶ。忘れると、たまっていた分が失われる
    return output.WrittenSpan.ToArray();
}

public static byte[] Decode(ReadOnlySpan<byte> input, int length)
{
    var text = new byte[length];
    var hi = new Cdf16[256]; var lo = new Cdf16[256 * 16];
    Array.Fill(hi, Cdf16.Uniform()); Array.Fill(lo, Cdf16.Uniform());

    var d = new RangeDecoder(input);
    int prev = 0;                                            // 符号化側と同じ手順で同じ文脈を作る
    for (int i = 0; i < length; i++)
    {
        int h = d.Symbol(0, ref hi[prev]);                   // 渡した 0 は無視される
        int b = h << 4 | d.Symbol(0, ref lo[prev * 16 + h]);
        text[i] = (byte)b;
        prev = b;
    }
    d.Finish();                                              // 使ったバイト数を返す。切れた入力は、たいてい例外になる
    return text;
}
```

末尾が 1〜2 バイトだけ切れた入力は、まれに例外にならず、違う値が返る。確実に知るには、外側に長さか検査値を付ける。

使える操作は 3 つだけである。

| 操作 | 書けるもの |
| --- | --- |
| `Bit(値, ref BitModel)` | 0 か 1 |
| `Symbol(値, ref Cdf16)` | 0〜15 |
| `Raw(値, ビット数)` | 予想できない値をそのまま。32 ビットまで |

## 6. 書き込み先と組み込み [確認済み]

### 6.1 配列、`IBufferWriter<byte>`、`PipeWriter`

```csharp
// using System.Buffers;
var context = new ListContext<Sale, SaleContext>();

byte[] bytes = ContextCoder.Encode(sales, context);          // 配列で受け取る

var output = new ArrayBufferWriter<byte>();
ContextCoder.Encode(ref output, sales, context);             // 書き込み先へ直接書く。途中の配列は作らない

List<Sale> back = ContextCoder.Decode(bytes, context);
List<Sale> first = ContextCoder.Decode(bytes, context, out int used);   // 使ったバイト数も受け取る
```

`PipeWriter` は、変数に取ってから渡す。`FlushAsync` を呼ぶまで、相手には届かない。

```csharp
// using System.IO.Pipelines;
PipeWriter pipeWriter = pipe.Writer;
ContextCoder.Encode(ref pipeWriter, sales, context);
await pipeWriter.FlushAsync();
```

`context` は使い回す。作り直すと、そのたびに表の確保が起きる。
同じ `context` を複数のスレッドで同時に使ってはいけない。Stream に渡したモデルは、書き終わるか読み終わるまで、同じスレッドでもほかに使わない。

### 6.2 MemoryPack

メンバーに属性を 1 つ付ける。ほかのメンバーは、いつもの MemoryPack の形のままになる。

```csharp
// using MemoryPack;
[MemoryPackable]
public partial class Report
{
    public string Title { get; set; } = "";

    [ContextPack<List<Sale>, ListContext<Sale, SaleContext>>]
    public List<Sale>? Sales { get; set; }

    public int Checksum { get; set; }
}
```

```csharp
byte[] bytes = MemoryPackSerializer.Serialize(report);
Report? back = MemoryPackSerializer.Deserialize<Report>(bytes);
```

### 6.3 ApexPack

```csharp
// using ApexPack;
[Packable]
public partial class Report
{
    public string Title { get; set; } = "";

    [Formatter(typeof(ApexContextFormatter<List<Sale>, ListContext<Sale, SaleContext>>))]
    public List<Sale>? Sales { get; set; }

    public int Checksum { get; set; }
}
```

```csharp
byte[] bytes = Serializer.Serialize(report);
Report back = Serializer.Deserialize<Report>(bytes);
```

1 つの型に、両方の属性を同時に付けてもよい。

### 6.4 付ける場所のこつ

- **一覧(`List<T>`)に付ける。** 要素の型に付けると、1 件ごとに学習がやり直しになる。売上 1,000 件で試すと、一覧に付ければ約 500 バイト、要素に付けると約 15,000 バイトだった。
- **すでに使っているメンバーには付けない。** バイト列が変わり、古いデータが読めなくなる。新しいメンバーを足して移す。
- 数バイトしかないメンバーには付けない。番号と終わりで 2〜6 バイトかかる。
- MemoryPack では、参照を含まない `struct` のメンバーに付けても**無視される**(警告も出ない)。クラスのメンバーに付ける。
- 壊れたデータを確実に見つけたいときは、外側に検査値を付ける。この形には検査値が入らない。

### 6.5 Stream

塊ごとに書く。学習は塊をまたいで続く。

```csharp
using (var writer = new ContextStreamWriter<Sale>(stream, new SaleContext()))
{
    foreach (Sale[] block in sales.Chunk(256)) writer.WriteBlock(block);
    writer.Complete();                       // 終わりの印。忘れると、読む側で例外になる
}

stream.Position = 0;                         // 同じ stream を続けて読むときだけ要る

var reader = new ContextStreamReader<Sale>(stream, new SaleContext());
var all = new List<Sale>();
while (reader.ReadBlock(all)) { }
```

**1 塊は数百件以上にする。** 塊 1 個につき、約 13 バイトの長さと検査値が付く。

| 売上 1,000 件の区切り方 | 全体の大きさ |
| --- | --- |
| 1,000 件ずつ | 539 バイト |
| 256 件ずつ | 577 バイト |
| 16 件ずつ | 1,320 バイト |
| 1 件ずつ | 13,142 バイト |

- 塊は、書いた順にすべて読む。途中の塊から読めるようにするには、書込み器に `independentBlocks: true` を渡す。その分、縮みにくくなり、塊の抜けや入れ替わりも見つからなくなる。
  - 塊の位置は、自分で覚えておく。`WriteBlock` を呼ぶ前の `stream.Position` である。
  - 読むときは、Stream の先頭で読込み器を作ってから、`stream.Position` を覚えた位置へ移し、`ReadBlock` を呼ぶ。
- 書込みや読込みで例外が出たら、その書込み器や読込み器は使えない。最初からやり直す。
- 破損と途中切れは、検査値と終わりの印で見つかり、例外になる。

## 7. 小さいメッセージをよく縮める [確認済み]

数件しかないデータでは、学習が間に合わない。先に見本で覚えさせておく。

```csharp
// messages は List<List<Sale>>。本番の 1 通と同じくらいの件数に分けた見本
var trained = new ListContext<Sale, SaleContext>();
byte[] learned = ContextCoder.Train(messages, trained);      // 覚えさせる。結果はファイルに保存できる

byte[] bytes = ContextCoder.Encode(threeSales, trained);
```

読む側は、保存した結果を読み込む。

```csharp
var context = new ListContext<Sale, SaleContext>();
context.LoadPrior(learned);
```

| 3 件だけ書いた場合(200 通りの平均) | 大きさ |
| --- | --- |
| MemoryPack | 91.6 バイト |
| 学習なし | 30.1 バイト |
| 事前学習あり | 6.7 バイト |

**書く側と読む側で、同じ学習結果を使うこと。** 違うと読めないか、違う値になる。
**学習結果には、見本の文字列がそのまま入る。** 秘密の文字列を見本に入れない。

### MemoryPack や ApexPack の中で使う

学習結果を返すモデルを作り、属性に指定する。

```csharp
public sealed class SalesContext : ListContext<Sale, SaleContext>
{
    private static readonly byte[] s_learned = File.ReadAllBytes("Sale.ctxprior");   // Train の戻り値を保存したもの
    protected override ReadOnlySpan<byte> Prior => s_learned;

    public override byte Plan => 2;                                    // 学習なしの 1 と区別する
    public override ContextModel<List<Sale>>? ForPlan(byte plan)       // 学習なしで書いた古いデータを読む
        => plan == 1 ? new ListContext<Sale, SaleContext>() : null;
}
```

```csharp
[ContextPack<List<Sale>, SalesContext>]                                // MemoryPack
[Formatter(typeof(ApexContextFormatter<List<Sale>, SalesContext>))]    // ApexPack
public List<Sale>? Sales { get; set; }
```

**`Plan` と `ForPlan` を忘れない。** 事前学習を後から足したときも、学習し直したときも、番号を増やし、前の形を `ForPlan` で返す。忘れると、保存済みのデータが**例外なしに違う値で読まれる**ことがある。

学習し直したときは、次のようにクラスを足す。古いクラスと、古い学習結果のファイルは消さない。

```csharp
public sealed class SalesContext3 : ListContext<Sale, SaleContext>
{
    private static readonly byte[] s_learned = File.ReadAllBytes("Sale.v3.ctxprior");
    protected override ReadOnlySpan<byte> Prior => s_learned;

    public override byte Plan => 3;
    public override ContextModel<List<Sale>>? ForPlan(byte plan)
        => plan switch { 1 => new ListContext<Sale, SaleContext>(), 2 => new SalesContext(), _ => null };
}
```

### Stream で使う

Stream に渡すのは、一覧ではなく要素のモデルである。一覧で包んで学習結果を読み込ませてから、中身のほうを渡す。

```csharp
var item = new SaleContext();
new ListContext<Sale>(item).LoadPrior(learned);              // item にも学習結果が入る
var writer = new ContextStreamWriter<Sale>(stream, item);
```

読む側も、同じ手順で作ったモデルを `ContextStreamReader<Sale>` に渡す。

## 8. D: ファイルを形式ごとに縮める [設計]

XML、C#、x86 などのファイルを、形式に合った文脈で縮める。戻したファイルは、空白や改行まで元と同じになる。

```csharp
var formats = new ContextFormatSet(new XmlFormat(), new CSharpFormat());   // 使う形式を登録する
byte[] bytes = formats.Encode(File.ReadAllBytes("order.xml"));             // 登録した形式と汎用の圧縮を試し、最も小さいもので書く
byte[] file = formats.Decode(bytes);
```

読む側にも、同じ形式を登録する。XSD を使う形式では、同じ XSD も要る。違えば、復号を始めずに例外になる。

### 自分の形式を足す

`ContextFormat<TDoc>` を継承し、次の 3 つを書く。

| 書くもの | 役割 |
| --- | --- |
| `TryParse` | バイト列を解析する。形式に合わなければ `false` を返す |
| `Write` | 解析した中身を、元のバイト列に書き戻す |
| `CreateModel` | 中身の書き方。4 章の `ContextModel<T>` と同じ |

書き方を間違えても、元に戻らない結果は出力されない。基底の型が実際に復号し、入力と同じかを確かめるためである。
そのときは `TryEncode` が `false` を返すので、ほかの形式や汎用の圧縮で書く。

次に来るものが限られる場所では、`Choices` を使う。候補が 1 個なら 0 ビットになる。
型の定義と各形式の設計は、[仕様書 11 章](Specification.md#11-形式ごとの圧縮) にある。

## 9. 使わないほうがよい場面

| 場面 | 理由 | 代わり |
| --- | --- | --- |
| 1 件を 0.1 マイクロ秒以下で処理したい | 計算が必要なので、MemoryPack だけより十数倍遅い(試作の注文 1 件で約 0.7〜1.0 マイクロ秒) | そのまま MemoryPack / ApexPack |
| 画像、音声、暗号化済みのデータ | もう予想できる規則がない | そのまま |
| 長い文章だけのデータ | 汎用の圧縮のほうが向く | Brotli、Zstandard |
| XML やソースコードの中身を `Text` で書く | 実際の XML 6 ファイルで、すべて Brotli に負けた(計算による見積もり) | Brotli。D ができたら D |
| 一部だけを取り出したい | 先頭から順にしか読めない | 塊を分ける |
| 秘密の値と、他人が選べる値を同じ表で学習する | 大きさから秘密を推測される恐れがある | 別々の塊にする |

## 10. 困ったとき

まず `Verify` を呼ぶ。手書きのモデルの間違いは、ほとんどこれで見つかる。

| 症状 | 疑うこと |
| --- | --- |
| 「種類の番号 … が範囲外です」が**書くとき**に出る | `Symbols` の種類数が足りない。または定義にない `enum` の値を書いた |
| 「文脈番号 … が範囲外です」 | `contexts` の数が足りない。「直前なし」の番号を数えていない |
| 読むときに「範囲外です」「途中で切れています」「UTF-8 として正しくありません」などが出る(文は壊れ方で変わる)。後ろのメンバーで MemoryPack や ApexPack の例外が出る | `v` の値を文脈に使っている。`Keep` で宣言していない。受信の途中で読んだ。書く側と読む側でモデルや学習結果が違う。`Finish` を呼んでいない(5 章) |
| 例外は出ないが、値が違う | 上と同じ原因がすべて当てはまる。ほかに、差の基準や覚える値に `v` を使っている。項目を書き忘れている。中身や学習結果を変えたのに `Plan` を増やしていない。データが壊れている |
| 復号のときに `NullReferenceException` や `ArgumentNullException` が出る | `TCoder.IsDecoding` を見ずに、`v` のメンバーの中へ触っている(4.3 節の 5) |
| 1 回目は読めて、2 回目から読めない。片方だけ起動し直すと読めない | 持ち越す値を `Keep` で宣言していない |
| 別の PC や、起動し直したアプリで読めないことがある | 文脈に `GetHashCode()` や浮動小数の計算を使っている |
| 「終わりの印の前で、データが切れています」 | `Complete` の呼び忘れ、または書込みの途中で止まったファイル |
| 「計画番号 … は使えません」 | `Plan` が 1〜252 でない |
| 「計画 … のデータを読むモデルがありません」 | `ForPlan` で古いモデルを返していない。または、相手が新しい版で書いた |
| 「計画の中身が違います」(Stream だけ) | 表の宣言を変えたのに `Plan` を増やしていない。または学習結果が違う。`Code` の中だけの変更は、Stream でも見つからない |
| 「事前学習のデータが、このモデルの形と合いません」 | 学習結果のファイルが壊れている。または、学習した後に表の宣言を変えた |
| 「モデルがほかで使われました」 | Stream に渡したモデルを、途中でほかにも使っている。専用のモデルを作る |
| 「復号後の大きさが上限を超えます」 | 1 通が大きすぎる。書くときには調べない。塊に分けるか、モデルで `Limits` を上書きする。例: `public override ContextLimits Limits => new(1L << 30, 0);`(0 は既定値)。すでに書いたデータも読める |
| あまり縮まない | 要素ごとに属性を付けている。`contexts` が多すぎる。塊が小さすぎる |
