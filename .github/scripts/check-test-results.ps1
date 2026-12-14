# Coreテストの結果(trx)を読み、失敗が「テンプレートが無いことによる既知の失敗」だけなら成功とする。
# テンプレートがある環境では、どの失敗も許さない。
param(
    [Parameter(Mandatory = $true)][string]$Trx,
    [Parameter(Mandatory = $true)][string]$Template
)
$ErrorActionPreference = 'Stop'
if (-not (Test-Path $Trx)) { Write-Error "テスト結果が見つからない: $Trx"; exit 1 }

[xml]$run = Get-Content -Raw -Encoding UTF8 $Trx
$results = @($run.TestRun.Results.UnitTestResult)
if ($results.Count -eq 0) { Write-Error 'テストが1件も実行されていない'; exit 1 }

$failed = @($results | Where-Object { $_.outcome -ne 'Passed' -and $_.outcome -ne 'NotExecuted' })
$templateMissing = -not (Test-Path $Template)
$knownClasses = '\.(QuoteRequestSheetTests|ItemDefaultsTests)\.'
$known = @($failed | Where-Object { $templateMissing -and $_.testName -match $knownClasses })
$unexpected = @($failed | Where-Object { -not ($templateMissing -and $_.testName -match $knownClasses) })

Write-Host ("合計 {0} 件、成功 {1} 件、既知の失敗 {2} 件、想定外の失敗 {3} 件" -f $results.Count, ($results.Count - $failed.Count), $known.Count, $unexpected.Count)
foreach ($t in $known) { Write-Host "  既知（テンプレート無し）: $($t.testName)" }
if ($unexpected.Count -gt 0) {
    foreach ($t in $unexpected) {
        Write-Host "::error::想定外の失敗: $($t.testName)"
        $msg = $t.Output.ErrorInfo.Message
        if ($msg) { Write-Host "    $msg" }
    }
    exit 1
}
exit 0
