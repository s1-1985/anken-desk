# 原価内訳・新旧比較（EstiCompareの移植）

Yasuが以前作った見積比較アプリ EstiCompare（`s1-1985/EstiCompare`、コミット 778a7ac）の機能を、このアプリへ移植する。

- **Yasuの指示（2026-12-13）**：「見積もりの新旧比較を作るのに、かつてこういうアプリを作っていた。せっかくなので機能を移植して有効活用して。AIのapiを使う設計になっているので、今回の移植ではAIまでは搭載しなくていい」。続けて「今回のアプリへは100％移植してもらわないと意味がない」。
- **範囲**：AIを使う機能を除き、すべて移植する。客提示用の内訳と実態値の二本立て、提示原価の逆算、自動補正（一発整合）を含む。
- **移植しないもの（AI）**：AI自動補正、ワンショットAI補正、出来高・段取のAI推定、送料・スクラップ・材料相場のAI推定、AIによる新旧監査・シナリオ分析、新旧の出来高・段取のAI整合。将来このアプリにAIを載せるときに改めて考える（外部AIは利用資格・会社許可の確認まで無効の方針はそのまま）。

## 段階

| 段階 | 内容 | 状態 |
|---|---|---|
| 1 | Core：計算・自動補正・新旧比較の指標と表・転記・逆算・複数Lot/複数品番の操作・JSON | PR #69（マージ済み） |
| 2a | 保存（DB schema 14の `cost_scenario` 表）とExcel出力（Core） | このPR |
| 2b | 新旧比較の画面（2列の内訳、指標、構成バー、利益ゲージ、対照表、印刷）と保存一覧の画面 | 未着手 |
| 3 | 複数Lot・複数品番の画面、機能間の取込、シナリオのライブラリ | 未着手 |

## 移植の対応表（段階1）

| EstiCompare | このアプリ（`src/AnkenDesk.Core`） |
|---|---|
| `types.ts` の DetailedEstimate・ProcessRow・MaterialComputation・LogisticsComputation・AdvancedAdjustment・QuantityPattern・BatchPart | `CostEstimate.cs`（`CostEstimate`・`CostProcessRow`・`CostMaterial`・`CostLogistics`・`CostAdjustments`・`CostLotPattern`・`CostBatchPart`）。JSONの項目名は同じ |
| `calculations.ts` 全体（外掛け/内掛け、`calculateEstimate`、`applyPatternOverride`、`calcProcessBreakdown`、`createPatternFromEstimate` など） | `CostCalculator.cs` |
| App.tsx `handleFitToSellPrice`・`handleAutoReconcile`（＝`computeAutoReconcile`） | `CostReconcile.FitToSellPrice`・`AutoReconcile` |
| MultiPatternSheet `reconcilePattern`・基準Lot・実態利益率・帳尻利管費率 | `CostReconcile.ReconcilePattern`、`CostMultiLot` |
| BatchCompareSheet `reconcilePart`・工程の追加/削除・材料建値/利管費/工程単価を揃える・不一致の検出 | `CostReconcile.ReconcilePart`、`CostBatch` |
| App.tsx の派生値（仕入実費、外掛け/内掛け、帳尻利管費率、売値フロア、架空利管費率、実態利益率、利管費率の警告など）と ㉘㉙㉚ の連動 | `CostSideMetrics`・`CostComparisonMetrics`、`CostComparison.SetTargetUnitPrice` ほか |
| ExcelGrid のスライド転記・全内訳の転記・工程の転記・工程の追加・実態加工費からの逆算（AIを使わない部分） | `CostComparison.SlideFromOld`・`CopyFullColumn`・`CopyProcesses`・`AddProcess`・`InferBreakdownFromCost` |
| CompareResults の対照表・交渉用メールの下書き（定型文） | `CostComparison.DiffTable`・`DraftNegotiationMail` |
| （保存形式） | `CostJson`（Lot別単価は `{"1":{...}}`） |

## 保存（段階2a）

- EstiCompareはクラウド（Firestore）に保存していた。このアプリでは業務DBの `cost_scenario` 表に保存する（DBの版を13から14へ上げる。移行の前にDBの控えを自動で作る）。
- 列：`id`（GUID）、`kind`（compare／multilot／batch）、`name`、`notes`、`part_number`（一覧・検索用。中身から決める）、`project_id`（営業案件、任意）、`anken_id`（見積、任意）、`data`（EstiCompareの Scenario と同じ項目名のJSON。AIの結果は持たない）、`revision`、`created_at`、`updated_at`。
- 上書き・削除は `revision` で、他の画面での更新と衝突しないか確かめる。種類は保存後に変えられない。
- 種類ごとの必須：新旧比較は旧と新の両方、複数Lotはベースと1〜20件のLot、複数品番は1〜10件の品番（EstiCompareの上限と同じ）。
- JSONが壊れた保存データは、一覧に「開けない」ものとして残し、削除はできる。
- 控え（データ一式の控え・復元）は版11〜14を受け付ける。

## Excel出力（段階2a）

- EstiCompareの「Excel出力」と同じ4シート（新旧見積書・旧単価明細・新単価明細・新旧比較サマリー）、同じ列と行。金額は小数2桁。
- 保存名は、このアプリの決まり（YYYYMMDD＋全角空白＋内容）に合わせて `YYYYMMDD　品番　新旧見積比較.xlsx`。元は `品番_新旧見積比較_YYYYMMDD.xlsx`。
- 工程の加工費は、元の `processCosts[番号−1]` ではなく行の位置で引く（対照表と同じ理由）。

## 移植で決めたこと・元と違う点

- 数値は元と同じdouble。JavaScriptの `Math.round`（0.5は+∞方向）と `toFixed(2)` に合わせた丸めを `CostCalculator.JsRound`・`Fixed2` に置いた。
- **対照表**：元は旧にだけある工程を表に出さなかった。このアプリでは「削除」として行を出す（合計行の差額の内訳が見えないため）。工程の加工費は、元の `processCosts[番号−1]` ではなく行の位置で引く。EstiCompareのデータでは番号と並び順が常に一致するので値は同じ。
- **実態加工費からの逆算**：元はAIに出来高・段取を聞く工程があった。AIを使わないため、反対側に同名の工程があればその出来高・段取、無ければ今の出来高・段取のまま賃率を逆算する（元でAIが値を返さなかったときと同じ動き）。
- 自動補正などの「アラート」は、画面に出す文として結果の `Messages`／`Error` に返す（文面は元のまま。AGENTS.mdへの言及だけ外した）。

## 検証

- 元のTypeScript（calculations.ts、App.tsxの`computeAutoReconcile`、`reconcilePattern`、`reconcilePart`、スライド転記）をこのコンテナのNode 22でそのまま動かし、ダミーの見積8件・Lot3件・スライド4件の結果を `tests/AnkenDesk.Core.Tests/Fixtures/esticompare-golden.json` に保存した。`CostEstimateGoldenTests` は、C#の結果がこれと1e-9以内で一致するかを確かめる。
- 丸めを外す・下限1000円を外す・残差の消し込みを外す、などの変更を一時的に入れると、このテストが失敗することを確かめた。
- 基準値を作ったスクリプトはリポジトリに入れていない（元のリポジトリのコードを抜き出して使うため）。作り直すときは、上の関数を抜き出し、同じダミー入力で実行する。
- 入力は品番 `DUMMY-001`・汎用の材質記号・一般的な工程名だけ。EstiCompareのサンプルデータ（samples.ts）は使っていない。
