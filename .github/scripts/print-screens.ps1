# 画面写真を、ジョブのログに base64 で書き出す（成果物を落とせない環境でも、ログから写真を取り出せるように）。
# 取り出し方は WINDOWS_CI.md。1行4000文字ずつ。
param([Parameter(Mandatory = $true)][string]$Dir)
if (-not (Test-Path $Dir)) { Write-Host '写真なし'; exit 0 }
foreach ($f in Get-ChildItem $Dir -Filter *.png | Sort-Object Name) {
    $b = [Convert]::ToBase64String([IO.File]::ReadAllBytes($f.FullName))
    Write-Host "@@SCREEN-BEGIN $($f.Name)"
    for ($i = 0; $i -lt $b.Length; $i += 4000) { Write-Host ('@@' + $b.Substring($i, [Math]::Min(4000, $b.Length - $i))) }
    Write-Host "@@SCREEN-END $($f.Name)"
}
