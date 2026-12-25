<#
.SYNOPSIS
docs/examples のサンプルを全部動かし、ファイル末尾の「出力」と同じ結果になるか確かめる。
#>
[CmdletBinding()]
param([string]$Configuration = 'Release')

$ErrorActionPreference = 'Stop'
$previousEncoding = [Console]::OutputEncoding
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
$failed = @()
try {
    $examples = Get-ChildItem (Join-Path $PSScriptRoot '../docs/examples') -Filter *.cs
    if (-not $examples) { throw 'サンプルがありません。' }
    foreach ($example in $examples) {
        $source = [System.IO.File]::ReadAllText($example.FullName).Replace("`r`n", "`n")
        if ($source -notmatch '(?s)/\* 出力\n(.+?)\n\*/\s*$') { throw "末尾に「出力」がありません: $($example.Name)" }
        $expected = $Matches[1]
        $actual = (& dotnet run --configuration $Configuration --file $example.FullName) -join "`n"
        if ($LASTEXITCODE -eq 0 -and $actual.TrimEnd() -ceq $expected) {
            Write-Host "合格: $($example.Name)"
        }
        else {
            $failed += $example.Name
            Write-Host "不合格: $($example.Name)（終了コード $LASTEXITCODE）`n--- 期待`n$expected`n--- 実際`n$actual"
        }
    }
}
finally { [Console]::OutputEncoding = $previousEncoding }
if ($failed) { throw "サンプルの結果が違います: $($failed -join ', ')" }
