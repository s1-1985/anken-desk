# 原価内訳・新旧比較（EstiCompareの移植）

Yasuが以前作った見積比較アプリ EstiCompare（`s1-1985/EstiCompare`、コミット 778a7ac）の機能を、このアプリへ移植する。

- **Yasuの指示（2026-12-13）**：「見積もりの新旧比較を作るのに、かつてこういうアプリを作っていた。せっかくなので機能を移植して有効活用して。AIのapiを使う設計になっているので、今回の移植ではAIまでは搭載しなくていい」。続けて「今回のアプリへは100％移植してもらわないと意味がない」。
- **範囲**：AIを使う機能を除き、すべて移植する。客提示用の内訳と実態値の二本立て、提示原価の逆算、自動補正（一発整合）を含む。
- **移植しないもの（AI）**：AI自動補正、ワンショットAI補正、出来高・段取のAI推定、送料・スクラップ・材料相場のAI推定、AIによる新旧監査・シナリオ分析、新旧の出来高・段取のAI整合。将来このアプリにAIを載せるときに改めて考える（外部AIは利用資格・会社許可の確認まで無効の方針はそのまま）。

## 段階

| 段階 | 内容 | 状態 |
|---|---|---|
| 1 | Core：計算・自動補正・新旧比較の指標と表・転記・逆算・複数Lot/複数品番の操作・JSON | PR #69（マージ済み） |
| 2a | 保存（DB schema 14の `cost_scenario` 表）とExcel出力（Core） | PR #70 |
| 2b | 新旧比較の画面（2列の内訳、指標、構成バー、利益ゲージ、対照表、印刷）と保存一覧の画面 | このPR（PR #70の上に積んだ） |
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

## 新旧比較の画面（段階2b）

左メニュー「案件」の「見積の新旧比較（原価内訳）」で開く（`src/AnkenDesk.App/CostCompareForm.cs`）。

| EstiCompare | このアプリ |
|---|---|
| 左の共通諸元（品番・品名・材質・投入量・完成品重量。新旧の両方に書く） | 画面上部の「新旧共通」の帯 |
| 左の旧単価・新単価の諸元（見積ロット・仕入実費・現行売価/目標売値とロック・目標利益率㉘㉙の連動・下限・上限・設定時期） | 各列の「1. 売値・利益」（`CostSidePanel`） |
| ExcelGrid の列（見積単価、全内訳の転記、スライド転記、構成バー、材料、加工工程の表、物流） | 各列の見出し・構成バー・「2. 材料」「3. 加工工程」「4. 物流」 |
| 内訳カードの帳尻利管費率・利管費率（外/内の切替）・その他調整・「売値に合わせる」「自動補正」 | 各列の「5. 利管費・調整」 |
| 上部の指標（積み上げ単価・架空利管費率・積み上げ−目標差・達成度・実態利益率・ProfitGauge） | 各列の「6. 計算結果」と利益ゲージ、画面上部の指標の帯（仕入比・売値比・新売値の下限・利管費率の警告） |
| CompareResults（価格カード・対照表・交渉メールの下書き） | タブ「比較結果」（メールは定型文。送信しない。コピーだけ） |
| PrintSheet（御見積書【旧単価】【新単価】） | 「印刷…」（印刷プレビュー。1ページに1列。社内用の値は載せない） |
| PrintSheet のExcel出力 | 「Excelに出力」（段階2aの `CostEstimateExcel`） |
| ScenarioLibrary（種類ごとの一覧・検索・開く・削除） | 「保存一覧から開く…」（`CostScenarioLibraryForm`。削除は確認画面あり） |

- 工程の表の補足（タクト秒・段取の分・円/分、新単価なら旧との出来高・段取の不一致と賃率の倍率、実態と客提示の比）は「参考」列に文字で出す。色だけでは示さない。
- 元の画面に入力欄が無かった値（利管費の固定調整・型費・客提示用利益率）も、保存形式・Excel・印刷に出る値なので入力欄を出した。固定調整は自動補正が端数を入れる欄。
- 元に無い操作：工程の削除（確認画面あり）。工程名を空欄にしても計算から外れるのは元と同じ。
- 数字の入力は、全角数字・カンマ・円記号・%を許す。読めない値は欄を赤くし、見積は書き換えない。
- 目標利益率（外掛け）に100%以上を入れたまま欄を離れると、99.99%に直して知らせる（元と同じ）。
- 保存していない変更があれば、画面上部に「● 保存していない変更があります」と出す。左メニューで別の画面へ移る・新規・開くの前に、保存するか確かめる（`ILeaveConfirm`）。アプリ本体を閉じるときは確かめない（他の画面と同じ。既知の制約）。
- 開いていた保存データを一覧で削除した場合、画面の内容は残し「未保存の新しい比較」に戻す。
- 複数Lot・複数品番の保存データは一覧に出るが、画面は段階3で作るため開けない（「この画面では開けない」と表示。削除はできる）。

### Windows実機で確かめること（段階2b）

1. 左メニュー「見積の新旧比較（原価内訳）」で開き、旧・新の2列が並ぶか。画面が狭いときにスクロールで全部の欄に届くか（1366×768でも）。
2. 品番などの共通諸元を入れると、両方の列に入るか。
3. ダミーの値を入れ、「自動補正（一発整合）」で積み上げ単価が売値に合い「✓ 整合済み」になるか。新単価でロックの有無により動きが変わるか。
4. 「旧からスライド転記」「← 旧の原価内訳を転記」「旧から工程コピー」「実態加工費から逆算」で、確認画面が出てから内容が変わるか。
5. 工程の表で方式を「kg単価」「一式」「直数字」に変えると、出来高・段取が灰色になり、単位が変わるか。
6. 保存 → 保存一覧から開く → 上書き保存 → 別名で保存 → 一覧で削除（確認画面）が通るか。営業案件のひも付けが残るか。
7. 入力途中に左メニューで別の画面を押すと、保存の確認が出るか。「キャンセル」で留まるか。
8. 「Excelに出力」でファイル名が `YYYYMMDD　品番　新旧見積比較.xlsx` になり、Excelで4シートが開けるか。
9. 「印刷…」のプレビューで、2ページ（旧・新）に社内用の値が載っていないか。BIZ UDPゴシックで文字が切れないか。
10. 125%表示で、ラベル・ボタンの文字が切れないか。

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
