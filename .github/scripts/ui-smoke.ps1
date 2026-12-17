# 画面の起動確認（WINDOWS_CI.md）。Windows PowerShell 5.1 で動かす。
# 空のデータでアプリを起動し、左の画面ボタンを順に押して、画面ごとに写真を撮る。
# 落ちた・エラーの画面が出た場合は失敗にする。写真は $OutDir に残す。
# ボタンはWindowsの窓（HWND）として探して押す。WinFormsのボタンは窓の文字がボタンの文字になる。
param(
    [Parameter(Mandatory = $true)][string]$Exe,
    [Parameter(Mandatory = $true)][string]$OutDir,
    # 社内テンプレート無しでビルドしたときは「見積依頼書の既定値」がテンプレート無しの例外を出す。それだけは既知として扱う。
    [switch]$TemplateMissing,
    # ダミーデータで起動するときのデータフォルダ（tools/AnkenDesk.CiSeed で作る）。空なら既定のデータ（空）。
    [string]$DataDir = '',
    # 写真と記録の名前の頭に付ける（空のデータの回と、ダミーデータの回を分ける）。
    [string]$Prefix = ''
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing @'
using System; using System.Collections.Generic; using System.Runtime.InteropServices; using System.Text; using System.Drawing; using System.Drawing.Imaging;
public static class W {
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr p, EnumProc f, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindowEnabled(IntPtr h);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int ht, bool repaint);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    public static string Text(IntPtr h) { var s = new StringBuilder(512); GetWindowText(h, s, 512); return s.ToString(); }
    public static string Class(IntPtr h) { var s = new StringBuilder(256); GetClassName(h, s, 256); return s.ToString(); }
    public static List<IntPtr> TopWindows(int pid) {
        var list = new List<IntPtr>();
        EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); if (p == pid && IsWindowVisible(h)) list.Add(h); return true; }, IntPtr.Zero);
        return list;
    }
    public static List<IntPtr> Children(IntPtr parent) {
        var list = new List<IntPtr>();
        EnumChildWindows(parent, (h, l) => { list.Add(h); return true; }, IntPtr.Zero);
        return list;
    }
    public static IntPtr FindButton(IntPtr parent, string text) {
        foreach (var h in Children(parent)) if (IsWindowVisible(h) && Class(h).IndexOf("BUTTON", StringComparison.OrdinalIgnoreCase) >= 0 && Text(h) == text) return h;
        return IntPtr.Zero;
    }
    public static string AllText(IntPtr parent) {
        var parts = new List<string>();
        foreach (var h in Children(parent)) { var t = Text(h); if (IsWindowVisible(h) && t.Length > 0) parts.Add(t); }
        return string.Join(" / ", parts);
    }
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    public static List<IntPtr> VisibleTabs(IntPtr parent) {
        var list = new List<IntPtr>();
        foreach (var h in Children(parent)) if (IsWindowVisible(h) && Class(h).IndexOf("SysTabControl32", StringComparison.OrdinalIgnoreCase) >= 0) list.Add(h);
        return list;
    }
    static int Ask(IntPtr h, uint m) { IntPtr r; if (SendMessageTimeout(h, m, IntPtr.Zero, IntPtr.Zero, 2, 3000, out r) == IntPtr.Zero) return -2; return (int)r.ToInt64(); }
    public static int TabCount(IntPtr h) { return Ask(h, 0x1304); }   // TCM_GETITEMCOUNT
    public static int CurTab(IntPtr h) { return Ask(h, 0x130B); }     // TCM_GETCURSEL
    public static void SelectTab(IntPtr h, int i) { PostMessage(h, 0x1330, new IntPtr(i), IntPtr.Zero); }   // TCM_SETCURFOCUS（選んだことを画面へ知らせる）
    public static void Click(IntPtr h) { PostMessage(h, 0x00F5, IntPtr.Zero, IntPtr.Zero); }
    public static void Close(IntPtr h) { PostMessage(h, 0x0010, IntPtr.Zero, IntPtr.Zero); }
    public static bool Shot(IntPtr h, string path) {
        RECT r; if (!GetWindowRect(h, out r)) return false;
        int w = r.R - r.L, ht = r.B - r.T; if (w < 10 || ht < 10) return false;
        using (var bmp = new Bitmap(w, ht)) using (var g = Graphics.FromImage(bmp)) { g.CopyFromScreen(r.L, r.T, 0, 0, bmp.Size); bmp.Save(path, ImageFormat.Png); }
        return true;
    }
}
'@
[W]::SetProcessDPIAware() | Out-Null

New-Item -ItemType Directory -Force $OutDir | Out-Null
$log = New-Object System.Collections.Generic.List[string]
$problems = New-Object System.Collections.Generic.List[string]
function Note([string]$s) { Write-Host $s; $log.Add($s) }
function Shot([IntPtr]$h, [string]$name) { $name = $Prefix + $name; if (-not [W]::Shot($h, (Join-Path $OutDir "$name.png"))) { Note "  写真なし: $name" } }

# 本体以外の窓（メッセージ・エラー・ダイアログ）を写して閉じる
function Dialogs([int]$processId, [IntPtr]$main, [string]$step) {
    $n = 0
    foreach ($h in [W]::TopWindows($processId)) {
        if ($h -eq $main) { continue }
        if ([W]::Class($h) -match 'tooltips_class32') { continue }   # 見出しなどのツールチップは窓として数えない
        $n++
        $title = [W]::Text($h); $text = [W]::AllText($h)
        Note "  別の窓: [$title] $text"
        Shot $h ("{0}-dialog{1}" -f $step, $n)
        if ($TemplateMissing -and $text -match 'テンプレートが見つかりません') { Note '  （既知：テンプレート無しのビルドのため）' }
        elseif ($title -match 'エラー|例外|Exception|Error' -or $text -match '例外|Exception|エラーが発生|できませんでした') { $problems.Add("$step : [$title] $text") }
        [W]::Close($h); Start-Sleep -Milliseconds 800
    }
    return $n
}

# 見えているタブを順に開いて写し、元のタブへ戻す。開いたときに中の画面を作るタブが多いので、落ちないかを見る。
# 入れ子のタブ（タブの中のタブ）は、外側を元へ戻したあとで回る。
function WalkTabs([IntPtr]$main, [string]$step) {
    $k = 0
    $dialogsToCheck = if ($step -eq '40-固定した案件を開く') {
        @(
            @{ Button = '別案件の記憶…（0件）'; Title = '相談に添える別案件の記憶'; Shot = '40b-別案件の記憶'; Opened = $false }
            @{ Button = '調達先別にまとめる…'; Title = '調達先別の見積催促'; Shot = '40c-調達先別の見積催促'; DraftButton = 'Outlookで下書きを開く'; Opened = $false }
            @{ Button = '複数品番を貼り付け…'; Title = '複数品番の貼り付け'; Shot = '40d-複数品番の貼り付け'; Opened = $false }
            @{ Button = '選んだ品番で見積を作る…'; Title = '登録済みの品番で見積を作る　｜　ダミー案件A 筐体の見直し'; Shot = '40e-品番から見積を作る'; Opened = $false }
            @{ Button = '調達先をまとめて追加…'; Title = '調達先の一括登録'; Shot = '40f-調達先の一括登録'; Opened = $false }
        )
    } else { @() }
    foreach ($t in [W]::VisibleTabs($main)) {
        $k++
        if ($p.HasExited) { return }
        if (-not [W]::IsWindowVisible($t)) { continue }
        $count = [W]::TabCount($t); $start = [W]::CurTab($t)
        if ($count -lt 2 -or $start -lt 0) { continue }
        for ($i = 0; $i -lt $count; $i++) {
            if ($i -eq $start) { continue }
            [W]::SelectTab($t, $i); Start-Sleep -Seconds 2
            if ($p.HasExited) { $problems.Add("$step のタブ$($i + 1)を開いたらアプリが終了した（終了コード $($p.ExitCode)）"); return }
            $name = '{0}-tabs{1}-{2}' -f $step, $k, ($i + 1)
            $cur = [W]::CurTab($t)
            if ($cur -ne $i) { $problems.Add("$step のタブ$($i + 1)に切り替わらない（いまの番号 $($cur + 1)）") }
            Shot $main $name
            Dialogs $p.Id $main $name | Out-Null
            foreach ($check in $dialogsToCheck | Where-Object { -not $_.Opened }) {
                $button = [W]::FindButton($main, $check.Button)
                if ($button -ne [IntPtr]::Zero) {
                    [W]::Click($button)
                    Start-Sleep -Seconds 2
                    $dialog = [W]::TopWindows($p.Id) | Where-Object { [W]::Text($_) -eq $check.Title }
                    if ($dialog) {
                        $check.Opened = $true
                        Note "固定した案件 : 「$($check.Title)」を開いた"
                        if ($check.DraftButton -and [W]::FindButton($dialog, $check.DraftButton) -eq [IntPtr]::Zero) {
                            $problems.Add("「$($check.Title)」の下書きボタンが表示されなかった")
                        }
                    }
                    Dialogs $p.Id $main $check.Shot | Out-Null
                }
            }
        }
        [W]::SelectTab($t, $start); Start-Sleep -Seconds 1
        Note "$step : タブの組$k（$count 枚）を順に開いた"
    }
    foreach ($check in $dialogsToCheck | Where-Object { -not $_.Opened }) {
        $problems.Add("固定した案件で「$($check.Title)」を開けなかった")
    }
}

# 借りたWindowsは毎回まっさらなので、既定のデータ（空）で起動する。--data-dir は既存のデータしか受け付けない。
Note "起動: $Exe"
if ($DataDir) {
    Note "データ: $DataDir"
    $p = Start-Process -FilePath $Exe -ArgumentList @('--data-dir', ('"' + $DataDir + '"')) -PassThru
} else {
    $p = Start-Process -FilePath $Exe -PassThru
}
$main = [IntPtr]::Zero
for ($i = 0; $i -lt 60 -and $main -eq [IntPtr]::Zero; $i++) {
    Start-Sleep -Seconds 1
    if ($p.HasExited) { break }
    $p.Refresh(); $main = $p.MainWindowHandle
}
if ($main -ne [IntPtr]::Zero -and [W]::Class($main) -eq '#32770') {
    $problems.Add('起動時にメッセージが出た: ' + [W]::AllText($main))
    Shot $main '00-start-message'
    $main = [IntPtr]::Zero
    if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force }
} elseif ($main -eq [IntPtr]::Zero) {
    $problems.Add('本体の窓が出なかった（終了コード: ' + $(if ($p.HasExited) { $p.ExitCode } else { '動作中' }) + '）')
    # 起動中に落ちたときは、.NETがWindowsのイベントログに残した例外を出す（原因を探す手がかり）
    try {
        Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = '.NET Runtime'; StartTime = (Get-Date).AddMinutes(-10) } -MaxEvents 3 -ErrorAction Stop |
            ForEach-Object { Write-Host '----- .NET Runtime のイベント -----'; Write-Host $_.Message }
    } catch { Write-Host ('.NET Runtime のイベントは読めなかった: ' + $_.Exception.Message) }
}

if ($main -ne [IntPtr]::Zero) {
    [W]::ShowWindow($main, 3) | Out-Null   # 最大化
    Start-Sleep -Seconds 3
    [W]::SetForegroundWindow($main) | Out-Null
    Dialogs $p.Id $main '00-start' | Out-Null
    Shot $main '00-home'

    # 押すと書き出し・外部接続・一括処理が走るボタンは押さない
    $screens = @(
        '営業案件', '案件一覧', '見積の新旧比較（原価内訳）', '複数Lot見積（数量別の単価）', '複数品番同時比較（一斉改定）',
        '横断検索', '資料・未分類', 'ファイル管理（二重Explorer）', '共通知識ライブラリ', '見積書メールを品番へ取り込む', '受信メールを品番へ仕分け',
        '既存ToDoとの連携', 'AI相談（手動連携）', '勝敗・粗利の集計', '既存フォルダを取り込む', 'Explorerでの変更の点検', '調達先マスター',
        '得意先・種別', '見積依頼書の既定値', '資料の分類ルール', 'データ一式の控え・復元', '設定・DBの控え')
    $n = 0
    foreach ($s in $screens) {
        $n++; $step = '{0:D2}' -f $n
        if ($p.HasExited) { $problems.Add("$s の前にアプリが終了した（終了コード $($p.ExitCode)）"); break }
        $b = [W]::FindButton($main, $s)
        if ($b -eq [IntPtr]::Zero) { Note "$step $s : ボタンが見つからない"; $problems.Add("$s のボタンが見つからない"); continue }
        [W]::Click($b)
        Start-Sleep -Seconds 3
        Dialogs $p.Id $main $step | Out-Null
        if ($p.HasExited) { $problems.Add("$s を開いたらアプリが終了した（終了コード $($p.ExitCode)）"); break }
        Shot $main ("{0}-{1}" -f $step, ($s -replace '[\\/:*?"<>|（）・ ]', ''))
        Note "$step $s : 開いた"
    }

    # 設定画面の中の「ホームの表示…」
    if (-not $p.HasExited) {
        $b = [W]::FindButton($main, 'ホームの表示…')
        if ($b -eq [IntPtr]::Zero) { $problems.Add('「ホームの表示…」のボタンが見つからない') }
        else {
            [W]::Click($b); Start-Sleep -Seconds 2
            $dlg = [W]::TopWindows($p.Id) | Where-Object { [W]::Text($_) -eq 'ホームの表示' } | Select-Object -First 1
            if ($dlg) { Shot $dlg '30-home-bands'; Note '30 ホームの表示 : 開いた'; [W]::Close($dlg); Start-Sleep -Seconds 1 }
            else { $problems.Add('「ホームの表示」の窓が出なかった') }
        }
    }
    if (-not $p.HasExited) {
        $b = [W]::FindButton($main, 'ホーム（要対応）')
        if ($b -ne [IntPtr]::Zero) { [W]::Click($b); Start-Sleep -Seconds 2; Dialogs $p.Id $main '31' | Out-Null; Shot $main '31-home-again' }
    }
    # ダミーデータの回だけ：画面の中のボタンをいくつか押して、落ちないかを見る。
    # 押すのは開く・読み直すだけ。保存・削除・書き出し・外部接続・一括処理は押さない。
    if ($DataDir) {
        $actions = @(
            @('ホーム（要対応）', 'ダミー案件A 筐体の見直し', '40-固定した案件を開く', 'tabs'),
            @('ホーム（要対応）', '期限の近い案件を見る', '41-期限の近い案件'),
            @('ホーム（要対応）', '確認事項を見る', '41b-期限切れの確認事項'),
            @('案件一覧', '案件を開く', '42-案件を開く', 'tabs'),
            @('調達先マスター', '調達先の実績を見る', '43-調達先の実績'),
            @('AI相談（手動連携）', '定型文…', '43b-相談の定型文', '相談の定型文'),
            @('営業案件', '読み直す', '44-営業案件を読み直す')
        )
        foreach ($a in $actions) {
            if ($p.HasExited) { $problems.Add("$($a[2]) の前にアプリが終了した（終了コード $($p.ExitCode)）"); break }
            $nav = [W]::FindButton($main, $a[0])
            if ($nav -eq [IntPtr]::Zero) { $problems.Add("$($a[0]) のボタンが見つからない"); continue }
            [W]::Click($nav); Start-Sleep -Seconds 3
            Dialogs $p.Id $main ($a[2] + '-nav') | Out-Null
            $b = [W]::FindButton($main, $a[1])
            if ($b -eq [IntPtr]::Zero) { Note "$($a[2]) : 「$($a[1])」が見つからない"; $problems.Add("「$($a[1])」のボタンが見つからない"); continue }
            [W]::Click($b); Start-Sleep -Seconds 3
            if ($p.HasExited) { $problems.Add("「$($a[1])」を押したらアプリが終了した（終了コード $($p.ExitCode)）"); break }
            Shot $main $a[2]
            if ($a.Count -gt 3 -and $a[3] -ne 'tabs') {
                $opened = [W]::TopWindows($p.Id) | Where-Object { [W]::Text($_) -eq $a[3] }
                if (-not $opened) { $problems.Add("「$($a[3])」の窓が出なかった") }
            }
            Dialogs $p.Id $main $a[2] | Out-Null
            Note "$($a[2]) : 押した"
            if ($a.Count -gt 3 -and $a[3] -eq 'tabs') { WalkTabs $main $a[2] }
        }
        # タブのある画面は、タブもすべて開く
        $tabScreens = @(
            @('見積の新旧比較（原価内訳）', '45-見積の新旧比較'),
            @('AI相談（手動連携）', '46-AI相談'),
            @('勝敗・粗利の集計', '47-勝敗粗利の集計'),
            @('得意先・種別', '48-得意先種別')
        )
        foreach ($t in $tabScreens) {
            if ($p.HasExited) { $problems.Add("$($t[1]) の前にアプリが終了した（終了コード $($p.ExitCode)）"); break }
            $nav = [W]::FindButton($main, $t[0])
            if ($nav -eq [IntPtr]::Zero) { $problems.Add("$($t[0]) のボタンが見つからない"); continue }
            [W]::Click($nav); Start-Sleep -Seconds 3
            Dialogs $p.Id $main ($t[1] + '-nav') | Out-Null
            WalkTabs $main $t[1]
        }
        # ノートPCに多い小さい画面（1366×768）でも、全画面を写す。ボタンが切れたり、はみ出したりしていないかを見る
        if (-not $p.HasExited) {
            [W]::ShowWindow($main, 9) | Out-Null   # 最大化を戻す
            Start-Sleep -Seconds 1
            [W]::MoveWindow($main, 0, 0, 1366, 768, $true) | Out-Null
            Start-Sleep -Seconds 2
            $small = @('ホーム（要対応）') + $screens
            $n = 0
            foreach ($s in $small) {
                $n++
                if ($p.HasExited) { $problems.Add("小さい画面の $s の前にアプリが終了した（終了コード $($p.ExitCode)）"); break }
                $b = [W]::FindButton($main, $s)
                if ($b -eq [IntPtr]::Zero) { Note "小さい画面 $s : ボタンが見つからない（左の一覧の外の可能性）"; continue }
                [W]::Click($b); Start-Sleep -Seconds 2
                $name = "small-{0:D2}-{1}" -f $n, ($s -replace '[\\/:*?"<>|（）・ ]', '')
                Dialogs $p.Id $main $name | Out-Null
                if ($p.HasExited) { $problems.Add("小さい画面で $s を開いたらアプリが終了した（終了コード $($p.ExitCode)）"); break }
                Shot $main $name
            }
            Note "小さい画面（1366×768）: $n 画面を写した"
            # 小さい画面でも、案件画面とタブのある画面は、タブをすべて写す
            $smallTabs = @(
                @('案件一覧', '案件を開く', 'small-42-案件を開く'),
                @('見積の新旧比較（原価内訳）', $null, 'small-45-見積の新旧比較'),
                @('AI相談（手動連携）', $null, 'small-46-AI相談'),
                @('勝敗・粗利の集計', $null, 'small-47-勝敗粗利の集計'),
                @('得意先・種別', $null, 'small-48-得意先種別')
            )
            foreach ($t in $smallTabs) {
                if ($p.HasExited) { $problems.Add("小さい画面の $($t[2]) の前にアプリが終了した（終了コード $($p.ExitCode)）"); break }
                $nav = [W]::FindButton($main, $t[0])
                if ($nav -eq [IntPtr]::Zero) { Note "小さい画面 $($t[0]) : ボタンが見つからない"; continue }
                [W]::Click($nav); Start-Sleep -Seconds 2
                Dialogs $p.Id $main ($t[2] + '-nav') | Out-Null
                if ($t[1]) {
                    $b = [W]::FindButton($main, $t[1])
                    if ($b -eq [IntPtr]::Zero) { Note "小さい画面 $($t[2]) : 「$($t[1])」が見つからない"; continue }
                    [W]::Click($b); Start-Sleep -Seconds 3
                    if ($p.HasExited) { $problems.Add("小さい画面で「$($t[1])」を押したらアプリが終了した（終了コード $($p.ExitCode)）"); break }
                    Dialogs $p.Id $main $t[2] | Out-Null
                }
                Shot $main $t[2]
                WalkTabs $main $t[2]
            }
            # 左メニューを畳むと、表に幅が回ることを写す。畳んだまま見積の新旧比較を開き、最後に広げ直す
            if (-not $p.HasExited) {
                $b = [W]::FindButton($main, '見積の新旧比較（原価内訳）')
                if ($b -ne [IntPtr]::Zero) { [W]::Click($b); Start-Sleep -Seconds 2 }
                $fold = [W]::FindButton($main, '« メニューを畳む')
                if ($fold -eq [IntPtr]::Zero) { $problems.Add('左メニューの「« メニューを畳む」が見つからない') }
                else {
                    [W]::Click($fold); Start-Sleep -Seconds 2
                    if ($p.HasExited) { $problems.Add("左メニューを畳んだらアプリが終了した（終了コード $($p.ExitCode)）") }
                    else {
                        Shot $main 'small-collapsed-見積の新旧比較'
                        if ([W]::FindButton($main, '見積の新旧比較（原価内訳）') -ne [IntPtr]::Zero) { $problems.Add('左メニューを畳んでも、メニューの項目が見えたまま') }
                        $open = [W]::FindButton($main, '»')
                        if ($open -eq [IntPtr]::Zero) { $problems.Add('畳んだ左メニューの「»」（広げる）が見つからない') }
                        else {
                            [W]::Click($open); Start-Sleep -Seconds 2
                            if ([W]::FindButton($main, 'ホーム（要対応）') -eq [IntPtr]::Zero) { $problems.Add('左メニューを広げ直しても、メニューの項目が出ない') }
                            else { Note '左メニュー：畳む・広げるを確かめた' }
                        }
                    }
                }
            }
        }
    }
    if (-not $p.HasExited) { $p.CloseMainWindow() | Out-Null; Start-Sleep -Seconds 3; if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force } }
}

$logFile = Join-Path $OutDir ($Prefix + 'ui-smoke.txt')
$log | Set-Content -Encoding UTF8 $logFile
if ($problems.Count -gt 0) {
    foreach ($x in $problems) { Write-Host "::error::$x" }
    $problems | Add-Content -Encoding UTF8 $logFile
    exit 1
}
Write-Host ('画面の起動確認' + $(if ($DataDir) { '（ダミーデータ）' } else { '' }) + ': 問題なし')
exit 0
