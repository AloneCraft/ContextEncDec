# ContextEncDec

次に来る値を予想しながら書いて、C# のデータを小さくするライブラリです。MemoryPack、ApexPack、Stream と一緒に使います。.NET 9・10・11 で使えます。

- **[図で分かる ContextEncDec(はじめての方へ)](https://alonecraft.com/ContextEncDec/guide.html)**
- **[しくみを見る(触って分かる 8 ページ)](https://alonecraft.com/ContextEncDec/how/)**
- **[製品ページ(大きさの比較・見本)](https://alonecraft.com/ContextEncDec/)**
- **[使い方](docs/Usage.md)**
- **[やさしい説明書](docs/Guide.md)**
- **[仕様書](docs/Specification.md)**
- **[AloneCraft](https://alonecraft.com/)**

## まず動かす

.NET 11 SDK を入れて、このフォルダーで実行します。

```powershell
dotnet run -c Release --file docs/examples/QuickStart.cs
```

```text
JSON          : 69,175 バイト
ContextEncDec : 500 バイト
元に戻った    : はい
```

関係がはっきりした練習用のデータなので、よく縮みます。ほかの見本は [docs/examples](docs/examples) にあります。

## 自分のプロジェクトで使う

パッケージは [v0.1.0 のリリース](https://github.com/AloneCraft/ContextEncDec/releases/tag/v0.1.0)で配っています。nuget.org には、まだ出していません。`.nupkg` を 1 つのフォルダーに保存して、置き場として登録します。

```powershell
dotnet nuget add source <保存したフォルダー> --name ContextEncDec
```

```powershell
dotnet add package ContextEncDec --version 0.1.0
```

MemoryPack と使うときは `ContextEncDec.MemoryPack`、ApexPack と使うときは `ContextEncDec.ApexPack` を足します。ApexPack の場合は、[ApexPack 1.0.1 のパッケージ](https://github.com/AloneCraft/ApexPack/releases/tag/v1.0.1)も同じフォルダーに保存してください。

0.x の版なので、使い方や保存の形が変わることがあります。ライセンスは、まだ決めていません。

## 開発する

| やること | コマンド |
| --- | --- |
| 本体の試験 | `dotnet test tests/ContextEncDec.Tests -c Release` |
| MemoryPack・ApexPack につなぐ試験 | `dotnet test tests/ContextEncDec.Hosts.Tests -c Release` |
| 見本がページの出力どおりに動くか確かめる | `./tools/Test-Examples.ps1` |
| 製品ページを `docs/_site` に組み立てる(docfx 2.81.0 が必要) | `./tools/Build-Pages.ps1` |

ApexPack 1.0.1 は nuget.org にありません。ApexPack につなぐ試験の前に、[ApexPack の配布ページ](https://github.com/AloneCraft/ApexPack/releases/tag/v1.0.1)のパッケージを取り込み、`dotnet nuget add source` で置き場を登録してください。

`prototype` は、設計を決めるために使った試作です。製品には含みません。
