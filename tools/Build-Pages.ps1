<#
.SYNOPSIS
製品ページを docs/_site に組み立てる。
#>
[CmdletBinding()]
param([string]$DocfxPath = 'docfx')

$ErrorActionPreference = 'Stop'
$docs = Join-Path (Split-Path -Parent $PSScriptRoot) 'docs'
$config = Join-Path $docs 'docfx.json'
$site = Join-Path $docs '_site'

& $DocfxPath metadata $config
if ($LASTEXITCODE -ne 0) { throw "docfx metadata に失敗しました($LASTEXITCODE)" }
& $DocfxPath build $config --warningsAsErrors
if ($LASTEXITCODE -ne 0) { throw "docfx build に失敗しました($LASTEXITCODE)" }

$updated = [DateTime]::UtcNow.AddHours(9).ToString('yyyy-MM-dd HH:mm') + ' JST'
$utf8 = [Text.UTF8Encoding]::new($false)
foreach ($file in Get-ChildItem -Path $site -Filter '*.html' -Recurse -File) {
    $html = [IO.File]::ReadAllText($file.FullName)
    if ($html.Contains('</footer>')) {
        $html = $html.Replace('</footer>', "<div class=`"page-updated-stamp`">ページ更新日時: $updated</div></footer>")
        [IO.File]::WriteAllText($file.FullName, $html, $utf8)
    }
}

foreach ($page in 'index.html', 'guide.html', 'text/Guide.html', 'text/Usage.html', 'text/Specification.html', 'api/index.html', 'examples/QuickStart.cs') {
    if (!(Test-Path (Join-Path $site $page))) { throw "できていないページがあります: $page" }
}
Write-Host "できました: $site"
