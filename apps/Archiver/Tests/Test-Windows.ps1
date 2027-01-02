# 本物の Windows で、登録 → 右クリックの圧縮と展開 → 一覧画面 → 解除 を順に試す。
# 今のユーザーの登録を書き換えるので、ふだん使う PC では、終わった後に登録し直す。
param([Parameter(Mandatory)][string]$Exe, [Parameter(Mandatory)][string]$Pictures)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type -Namespace Native -Name Window -MemberDefinition '[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);'
$Exe = (Resolve-Path $Exe).Path
New-Item -ItemType Directory -Force $Pictures | Out-Null
$Pictures = (Resolve-Path $Pictures).Path
$root = Join-Path ([IO.Path]::GetTempPath()) ("ced-" + [guid]::NewGuid().ToString('N'))
$shell = New-Object -ComObject Shell.Application

function Check([bool]$ok, [string]$what) { if (!$ok) { Take '失敗'; throw "失敗: $what" }; Write-Host "合格: $what" }
function Take([string]$name) {
    $area = [Windows.Forms.Screen]::PrimaryScreen.Bounds
    $picture = New-Object Drawing.Bitmap $area.Width, $area.Height
    $g = [Drawing.Graphics]::FromImage($picture)
    $g.CopyFromScreen($area.Location, [Drawing.Point]::Empty, $area.Size)
    $picture.Save((Join-Path $Pictures "$name.png"))
    $g.Dispose(); $picture.Dispose()
}
function WaitFor([scriptblock]$ready, [int]$seconds = 60) {
    for ($i = 0; $i -lt $seconds * 5; $i++) { if (& $ready) { return $true }; Start-Sleep -Milliseconds 200 }
    return $false
}
function WaitQuiet { WaitFor { !(Get-Process ContextArchiver -ErrorAction SilentlyContinue) } | Out-Null }
function Run([string[]]$list) { $p = Start-Process $script:Exe $list -PassThru; if (!$p.WaitForExit(60000)) { Take '止まった'; $p.Kill(); throw "終わりません: $list" }; $p.ExitCode }
function Hashes([string]$folder) { Get-ChildItem $folder -Recurse -File | ForEach-Object { $_.FullName.Substring($folder.Length) + ' ' + (Get-FileHash $_.FullName).Hash } | Sort-Object }

# 画面の部品の名前と場所を読み、窓からはみ出したり重なったりしていないか確かめる。
function Look([Diagnostics.Process]$p, [string[]]$buttons) {
    $p.Refresh()
    $window = [Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
    $all = @($window.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition))
    $frame = $window.Current.BoundingRectangle
    $found = @($all | Where-Object { $_.Current.ControlType.ProgrammaticName -eq 'ControlType.Button' -and $_.Current.FrameworkId -eq 'WinForm' -and !$_.Current.IsOffscreen })
    foreach ($b in $found) { Write-Host "  ボタン [$($b.Current.Name)] $($b.Current.BoundingRectangle) 使える=$($b.Current.IsEnabled)" }
    Check (!(Compare-Object $buttons @($found | ForEach-Object { $_.Current.Name }))) 'ボタンがそろっている'
    Check (@($found | Where-Object { !$frame.Contains($_.Current.BoundingRectangle) }).Count -eq 0) 'ボタンが窓からはみ出さない'
    $over = 0
    for ($i = 0; $i -lt $found.Count; $i++) { for ($k = $i + 1; $k -lt $found.Count; $k++) { if ($found[$i].Current.BoundingRectangle.IntersectsWith($found[$k].Current.BoundingRectangle)) { $over++ } } }
    Check ($over -eq 0) 'ボタンが重ならない'
    $all | Where-Object { $_.Current.ControlType.ProgrammaticName -in 'ControlType.Text', 'ControlType.ListItem', 'ControlType.DataItem' } | ForEach-Object { Write-Host "  文字 [$($_.Current.Name)] $($_.Current.BoundingRectangle)"; $_.Current.Name }
}

try {
    $box = Join-Path $root '箱'
    New-Item -ItemType Directory "$box\資料\写真", "$box\資料\空" | Out-Null
    1..2000 | ForEach-Object { "$_,東京,$($_ * 7 % 100)" } | Set-Content -Encoding UTF8 "$box\資料\売上.csv"
    1..500 | ForEach-Object { "$_ 行目の説明です。" } | Set-Content -Encoding UTF8 "$box\資料\説明 その1.txt"
    Copy-Item "$env:windir\System32\notepad.exe" "$box\資料\写真\道具.exe"
    1..6 | ForEach-Object { "メモ $_" | Set-Content -Encoding UTF8 "$box\メモ & $_.txt" }

    Check ((Run '--register', '--quiet') -eq 0) '登録できる'
    $command = (Get-Item 'HKCU:\Software\Classes\Directory\shell\ContextArchiver.Pack\command').GetValue('')
    Check ($command -eq "`"$env:LOCALAPPDATA\Programs\ContextArchiver\ContextArchiver.exe`" --pack `"%1`"") '写した exe を呼ぶ'
    Check ((Run '--register', '--quiet') -eq 0) 'もう一度登録しても困らない'

    $item = $shell.Namespace($box).ParseName('資料')
    $verbs = @($item.Verbs() | ForEach-Object { $_.Name })
    Check ($verbs -contains '圧縮 (.ced)') 'フォルダーの右クリックに「圧縮」が出る'
    $item.InvokeVerb('ContextArchiver.Pack')
    Check (WaitFor { Test-Path "$box\資料.ced" }) '右クリックでフォルダーを圧縮する'
    WaitQuiet

    $item = $shell.Namespace($box).ParseName('資料.ced')
    $verbs = @($item.Verbs() | ForEach-Object { $_.Name })
    Check ($verbs -contains 'ここに展開') '書庫の右クリックに「ここに展開」が出る'
    $item.InvokeVerb('unpack')
    Check (WaitFor { Test-Path "$box\資料 (2)" }) '右クリックで展開する'
    WaitQuiet
    Check (!(Compare-Object (Hashes "$box\資料") (Hashes "$box\資料 (2)"))) '展開した中身が元と同じ'
    Check (Test-Path "$box\資料 (2)\空") '空のフォルダーも戻る'

    $items = $shell.Namespace($box).Items()
    $items.Filter(0x40, '*.txt')
    Check ($items.Count -eq 6) '6 個を選ぶ'
    $items.InvokeVerbEx('ContextArchiver.Pack')
    Check (WaitFor { Test-Path "$box\箱.ced" }) 'いくつも選んで圧縮する'
    WaitQuiet
    Check (@(Get-ChildItem $box -Filter *.ced).Count -eq 2) '1 つの書庫にまとまる'
    $shell.Namespace($box).ParseName('箱.ced').InvokeVerb('unpack')
    Check (WaitFor { Test-Path "$box\箱" }) '名前のフォルダーに展開する'
    WaitQuiet
    Check (@(Get-ChildItem "$box\箱" -File).Count -eq 6) '6 個とも入っている'
    Check (@(Get-ChildItem $box -Force | Where-Object Name -match '\.(work|part)$').Count -eq 0) '作業用のファイルが残らない'

    # ダブルクリックと同じ道で一覧画面を開く。
    Start-Process "$box\資料.ced"
    Check (WaitFor { $script:p = Get-Process ContextArchiver -ErrorAction SilentlyContinue; $p -and $p.MainWindowTitle -like '資料.ced*' }) 'ダブルクリックで一覧画面が開く'
    Start-Sleep 2
    [Native.Window]::SetForegroundWindow($p.MainWindowHandle) | Out-Null
    Take '1 一覧'
    $buttons = '上へ', '開く...', '圧縮...', 'すべて展開', '選んだものを取り出す...', '右クリックから外す'
    $texts = @(Look $p $buttons)
    Check ($texts -contains '資料') '一番上のフォルダーが一覧に出る'
    [Windows.Forms.SendKeys]::SendWait('{ENTER}')
    Start-Sleep 1
    Take '2 フォルダーの中'
    $texts = @(Look $p $buttons)
    Check (($texts -contains '売上.csv') -and ($texts -contains '写真') -and ($texts -contains '空')) 'Enter でフォルダーの中へ入る'
    $p.CloseMainWindow() | Out-Null
    Check ($p.WaitForExit(10000)) '一覧画面が閉じる'

    $p = Start-Process $Exe -PassThru
    Start-Sleep 4
    Take '3 何も開いていない'
    Look $p $buttons | Out-Null
    $p.CloseMainWindow() | Out-Null
    $p.WaitForExit(10000) | Out-Null

    Set-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\ContextArchiver' DisplayVersion '0.1.0'
    $p = Start-Process $Exe -PassThru
    Start-Sleep 4
    Look $p @($buttons | ForEach-Object { $_ -replace '右クリックから外す', '右クリックの登録を更新' }) | Out-Null
    $p.CloseMainWindow() | Out-Null
    $p.WaitForExit(10000) | Out-Null

    Get-ChildItem (Join-Path $PSScriptRoot 'Formats') -Filter '*-混合.ced' | ForEach-Object {
        $folder = (New-Item -ItemType Directory (Join-Path $root $_.BaseName)).FullName
        Copy-Item $_.FullName $folder
        $shell.Namespace($folder).ParseName($_.Name).InvokeVerb('unpack')
        Check (WaitFor { Test-Path "$folder\混ざったもの\売上.csv" }) "前の版の書庫を右クリックで展開する ($($_.Name))"
        WaitQuiet
    }

    [IO.File]::WriteAllBytes("$box\壊れた.ced", [byte[]](1..100))
    $p = Start-Process $Exe "--unpack `"$box\壊れた.ced`"" -PassThru
    Start-Sleep 5
    Take '4 壊れた書庫'
    Check (!$p.HasExited) '壊れた書庫を知らせる'
    $p.Kill(); $p.WaitForExit()

    Check ((Run '--unregister', '--quiet') -eq 0) '解除できる'
    Check (!(Test-Path 'HKCU:\Software\Classes\Directory\shell\ContextArchiver.Pack')) '右クリックから消える'
    Check (!(Test-Path 'HKCU:\Software\Classes\ContextArchiver.Archive')) '関連付けが消える'
}
finally {
    Get-Process ContextArchiver -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $Exe -or $_.Path -like "$env:LOCALAPPDATA\Programs\ContextArchiver\*" } | Stop-Process -Force
    Remove-Item $root -Recurse -Force -ErrorAction SilentlyContinue
}
