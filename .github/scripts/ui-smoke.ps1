# 画面の起動確認（WINDOWS_CI.md）。Windows PowerShell 5.1 で動かす。
# 空のデータでアプリを起動し、左の画面ボタンを順に押して、画面ごとに写真を撮る。
# 落ちた・エラーの画面が出た場合は失敗にする。写真は $OutDir に残す（Actionsの成果物）。
param(
    [Parameter(Mandatory = $true)][string]$Exe,
    [Parameter(Mandatory = $true)][string]$OutDir
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing, Microsoft.VisualBasic
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Win { [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h); [DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); }
'@
[Win]::SetProcessDPIAware() | Out-Null
$A = [System.Windows.Automation.AutomationElement]
$Scope = [System.Windows.Automation.TreeScope]

New-Item -ItemType Directory -Force $OutDir | Out-Null
$log = New-Object System.Collections.Generic.List[string]
$problems = New-Object System.Collections.Generic.List[string]
function Note([string]$s) { Write-Host $s; $log.Add($s) }

function Shot([System.Windows.Automation.AutomationElement]$el, [string]$name) {
    $r = $el.Current.BoundingRectangle
    if ($r.Width -lt 10 -or $r.Height -lt 10) { Note "  写真なし（大きさ0）: $name"; return }
    $bmp = New-Object System.Drawing.Bitmap ([int]$r.Width), ([int]$r.Height)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen([int]$r.X, [int]$r.Y, 0, 0, $bmp.Size)
    $bmp.Save((Join-Path $OutDir "$name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
}

function TopWindows([int]$processId) {
    $cond = New-Object System.Windows.Automation.PropertyCondition($A::ProcessIdProperty, $processId)
    return @($A::RootElement.FindAll($Scope::Children, $cond))
}

function Texts($el) {
    $cond = New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
    return (@($el.FindAll($Scope::Descendants, $cond)) | ForEach-Object { $_.Current.Name } | Where-Object { $_ }) -join ' / '
}

# 本体以外の窓（メッセージ・エラー・ダイアログ）を写して閉じる
function Dialogs([int]$processId, $main, [string]$step) {
    $found = 0
    foreach ($w in TopWindows $processId) {
        if ($w.Current.NativeWindowHandle -eq $main.Current.NativeWindowHandle) { continue }
        $found++
        $title = $w.Current.Name; $text = Texts $w
        Note "  別の窓: [$title] $text"
        Shot $w ("{0}-dialog{1}" -f $step, $found)
        if ($title -match 'エラー|例外|Exception|Error' -or $text -match '例外|Exception|エラーが発生|できませんでした') { $problems.Add("$step : [$title] $text") }
        try { ($w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)).Close() } catch { [System.Windows.Forms.SendKeys]::SendWait('{ESC}') }
        Start-Sleep -Milliseconds 800
    }
    return $found
}

function Click($root, [string]$name) {
    $cond = New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, $name)),
        (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)))
    $b = $root.FindFirst($Scope::Descendants, $cond)
    if ($b -eq $null) { return $false }
    ($b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)).Invoke()
    return $true
}

# 借りたWindowsは毎回まっさらなので、既定のデータ（空）で起動する。--data-dir は既存のデータしか受け付けない。
Note "起動: $Exe"
$p = Start-Process -FilePath $Exe -PassThru
$main = $null
for ($i = 0; $i -lt 60 -and $main -eq $null; $i++) {
    Start-Sleep -Seconds 1
    if ($p.HasExited) { break }
    $p.Refresh()
    if ($p.MainWindowHandle -ne [IntPtr]::Zero) { $main = $A::FromHandle($p.MainWindowHandle) }
}
if ($main -ne $null -and $main.Current.ClassName -eq '#32770') {
    # 本体より先にメッセージが出た（起動時のエラーなど）
    $problems.Add('起動時にメッセージが出た: ' + (Texts $main))
    Shot $main '00-start-message'
    $main = $null
    if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force }
} elseif ($main -eq $null) {
    if (-not $p.HasExited) { Dialogs $p.Id ([System.Windows.Automation.AutomationElement]::RootElement) '00-start' | Out-Null }
    $problems.Add('本体の窓が出なかった（終了コード: ' + $(if ($p.HasExited) { $p.ExitCode } else { '動作中' }) + '）')
} else {
    $win = $main.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)
    try { $win.SetWindowVisualState([System.Windows.Automation.WindowVisualState]::Maximized) } catch {}
    Start-Sleep -Seconds 3
    [Win]::SetForegroundWindow([IntPtr]$main.Current.NativeWindowHandle) | Out-Null
    Dialogs $p.Id $main '00-start' | Out-Null
    Shot $main '00-home'
    $bcond = New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
    $buttons = @($main.FindAll($Scope::Descendants, $bcond))
    Note ("本体の窓: [{0}] ボタン {1} 個: {2}" -f $main.Current.Name, $buttons.Count, ((@($buttons | Select-Object -First 40 | ForEach-Object { $_.Current.Name })) -join ' | '))

    # 押すと書き出し・外部接続・一括処理が走るボタンは押さない
    $screens = @(
        '営業案件', '案件一覧', '見積の新旧比較（原価内訳）', '複数Lot見積（数量別の単価）', '複数品番同時比較（一斉改定）',
        '横断検索', '資料・未分類', 'ファイル管理（二重Explorer）', '見積書メールを品番へ取り込む', '受信メールを品番へ仕分け',
        '既存ToDoとの連携', 'AI相談（手動連携）', '勝敗・粗利の集計', '既存フォルダを取り込む', '調達先マスター',
        '得意先・種別', '見積依頼書の既定値', '資料の分類ルール', 'データ一式の控え・復元', '設定・DBの控え')
    $n = 0
    foreach ($s in $screens) {
        $n++; $step = '{0:D2}' -f $n
        if ($p.HasExited) { $problems.Add("$s の前にアプリが終了した（終了コード $($p.ExitCode)）"); break }
        if (-not (Click $main $s)) { Note "$step $s : ボタンが見つからない"; $problems.Add("$s のボタンが見つからない"); continue }
        Start-Sleep -Seconds 3
        Dialogs $p.Id $main $step | Out-Null
        if ($p.HasExited) { $problems.Add("$s を開いたらアプリが終了した（終了コード $($p.ExitCode)）"); break }
        Shot $main ("{0}-{1}" -f $step, ($s -replace '[\\/:*?"<>|（）・ ]', ''))
        Note "$step $s : 開いた"
    }

    # 設定画面の中の「ホームの表示…」
    if (-not $p.HasExited -and (Click $main 'ホームの表示…')) {
        Start-Sleep -Seconds 2
        $dlg = TopWindows $p.Id | Where-Object { $_.Current.Name -eq 'ホームの表示' } | Select-Object -First 1
        if ($dlg) { Shot $dlg '30-home-bands'; Note '30 ホームの表示 : 開いた'; ($dlg.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)).Close() }
        else { $problems.Add('「ホームの表示」の窓が出なかった') }
        Start-Sleep -Seconds 1
    }
    if (-not $p.HasExited -and (Click $main 'ホーム（要対応）')) { Start-Sleep -Seconds 2; Shot $main '31-home-again'; Dialogs $p.Id $main '31' | Out-Null }
    if (-not $p.HasExited) { $p.CloseMainWindow() | Out-Null; Start-Sleep -Seconds 3; if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force } }
}

$log | Set-Content -Encoding UTF8 (Join-Path $OutDir 'ui-smoke.txt')
if ($problems.Count -gt 0) {
    foreach ($x in $problems) { Write-Host "::error::$x" }
    $problems | Add-Content -Encoding UTF8 (Join-Path $OutDir 'ui-smoke.txt')
    exit 1
}
Write-Host '画面の起動確認: 問題なし'
exit 0
