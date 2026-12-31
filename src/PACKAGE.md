# ContextEncDec

次に来る値を予想しながら書いて、C# のデータを小さくするライブラリです。.NET 9・10・11 で使えます。

| パッケージ | 中身 |
| --- | --- |
| `ContextEncDec` | 本体。Stream に書くときは、これだけで使えます |
| `ContextEncDec.MemoryPack` | MemoryPack と一緒に使う部品 |
| `ContextEncDec.ApexPack` | ApexPack と一緒に使う部品。`[Packable]` を使うには `ApexPack.Generator` も必要です |

3 つは同じ版をそろえて使ってください。0.x の版なので、使い方や保存の形が変わることがあります。

- [図で分かる ContextEncDec](https://alonecraft.com/ContextEncDec/guide.html)
- [使い方](https://github.com/AloneCraft/ContextEncDec/blob/main/docs/Usage.md)
