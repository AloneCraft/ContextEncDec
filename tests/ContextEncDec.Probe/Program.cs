using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using ContextEncDec.Probe;

// 引数なし: 見本を書いた結果のハッシュを表示する。環境を変えて起動し、同じ結果になるかを確かめるために使う。
// write-golden <フォルダー>: 固定した見本を作り直す。バイト列が変わる仕様の変更をしたときだけ使う。
// allocations: 2 回目からの書込みで確保した量を表示する。
if (args is ["allocations"]) { foreach (string line in Allocations.Lines()) Console.WriteLine(line); return; }
if (args is ["write-golden", var folder]) { Golden.Write(folder); return; }
Console.WriteLine($"# {Environment.Version} Avx2={Avx2.IsSupported} Vector128={Vector128.IsHardwareAccelerated} Vector256={Vector256.IsHardwareAccelerated}");
foreach (string line in Results.Lines()) Console.WriteLine(line);
