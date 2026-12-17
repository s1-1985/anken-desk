# 共同開発の進め方と引き継ぎ（Claude ⇄ ChatGPT）

2026-12-11 作成。開発はClaude（Claude Code）とChatGPT（Codex）の2者で並行して進める。最終判断はユーザー本人。本書は、作業の重複・衝突・引き継ぎ漏れを防ぐための約束である。仕様の正本は[DECISIONS.md](DECISIONS.md)、進捗の入口は[STATUS.md](STATUS.md)のまま変えない。

## 1. 着手前

1. 最新の`main`を取得する。
2. 開いているPRの一覧と、各PRの変更ファイルを確認する（`gh api repos/s1-1985/anken-desk/pulls?state=open`）。**開いているPRが、着手中の宣言を兼ねる。**
3. 本書の「5. 引き継ぎ記録」の最新の項目、STATUS.mdの冒頭、相手の直近PRの本文を読む。
4. 相手の開いているPRと同じファイルを大きく変える作業は、始めない。避けられない場合は、先にユーザーへ確認する。

## 2. 着手したら

- 最初のコミットを作った時点で、main向けのドラフトPRを出す。題名の先頭に担当を付ける（例：`[Claude] …`、`[ChatGPT] …`）。
- 作業中は題名の末尾に「（作業中）」を付ける。本文に「引き継ぎ」節を書き終えたら外す。**「（作業中）」の付いたPRはマージしない。** 途中でマージすると、後から積んだコミットがmainに入らない（2026-12-11、PR #53・#54で実際に起きた）。
- 「マージしてよい」と伝えたPRには、新しい作業を積まない。次の作業は、そのPRがマージされた後に新しいPRで出す。
- PR本文の冒頭に「作業範囲」として、変更する予定のファイルとやらないことを書く。範囲が変わったら更新する。
- ブランチ名：ChatGPTは`codex/<内容>`。Claudeは、実行環境が指定するブランチを使う。

## 3. 終えるとき（PR本文と本書の両方に書く）

PR本文の末尾に「引き継ぎ」節を置き、次を書く。同じ内容を、本書の「5. 引き継ぎ記録」の先頭へ1項目として追記する（新しいものを上）。

- やったこと（利用者から見た変化）
- 変更したファイル
- 検証：環境、変更前後のテスト件数（成功／失敗／スキップ）、ビルド結果
- 未検証：特にWindows実機・Outlookで確認が要る項目
- 次の担当への注意：触ると壊れやすい所、守るべき互換性、残した課題

あわせて、機能単位の仕様書（例：MAIL_TRACKING.md）とSTATUS.mdを更新する。

## 4. 検証環境の違い（どちらの報告かを必ず書く）

| 担当 | 見積依頼書テンプレート | Coreテストの見え方 |
|---|---|---|
| ChatGPT | 試用版と同じテンプレートをローカルで指定できる | 全件成功が基準 |
| Claude | 持たない（公開リポジトリに入れない社内資料） | テンプレート関連13件が失敗するのが基準。診断用コピーでテンプレート参照だけ外して比較する |

どちらもLinux上の.NET SDK 8.0.428で、Windows実機・Outlookは確認できない。実機確認はユーザーが行う。確認前に「動いた」と書かない。

## 5. 引き継ぎ記録（新しいものを上）

### 2026-12-18 ChatGPT：複数品番への調達先の一括登録（PR #136）

- 「進捗・催促」の「調達先をまとめて追加…」で調達先1社と複数の見積を選び、対象品番への調達先登録を一括で行う。結果に新規登録数と登録済み件数を表示する。
- 変更は `ProjectProgressForm.cs`、`ProjectSupplierAssignmentForm.cs`、`AnkenDb.Suppliers.cs`、`ProjectProgressTests.cs`、`ui-smoke.ps1`、`PROJECT_PROGRESS.md`、`STATUS.md`、`GAP_ANALYSIS.md`、`COLLABORATION.md`。
- Linux、.NET SDK 8.0.428、社内テンプレートなし。変更前785件中772成功・13失敗・0スキップ、変更後788件中775成功・13失敗・0スキップ。追加3件成功。失敗13件は社内テンプレート関連。Releaseビルド成功。
- Windows CIでは固定したダミー案件から一括登録画面を開く。会社PCでの登録操作は未確認。
- 登録は直接関連する見積を対象とする。閉じた案件・調達先の削除・他の案件への見積の移動を同一トランザクションで確認する。登録済みの依頼日・回答・単価を保持する。新規の依頼日は未記録で、DB schemaは19。

### 2026-12-18 ChatGPT：登録済みの品番から見積を作る（PR #135）

- 案件の「品番だけ（見積なし）」で、選択した品番・品名を見積登録画面に引き継ぐ。登録後は同じ営業案件の「見積のある品番」から開ける。
- 変更は `RegisterForm.cs`、`SalesProjectsForm.cs`、`AnkenDb.cs`、`AnkenDb.ProjectPartQuote.cs`、`AnkenRegistrar.cs`、`AnkenRegistrarTests.cs`、`CiSeed/Program.cs`、`ui-smoke.ps1`、`PROJECT_HIERARCHY.md`、`STATUS.md`、`GAP_ANALYSIS.md`、`COLLABORATION.md`。
- Linux、.NET SDK 8.0.428、社内テンプレートなし。変更前780件中767成功・13失敗・0スキップ、変更後785件中772成功・13失敗・0スキップ。既存の成否は全件一致。追加5件成功。失敗13件は社内テンプレート関連。Releaseビルド成功（既存警告5件）。
- 会社PCでの登録画面・既存の見積依頼書テンプレートを使う作業は未確認。Windows CIではダミー案件の品番から登録画面が開くことを確認する。
- 元の品番から見積への切り替えはDBの同じトランザクションで行う。品番・得意先の不一致、同じ案件に同品番の見積がある場合、完了済み案件は拒否する。フォルダは作成途中と完成名を分け、同時登録の失敗側が先に作ったフォルダを片付けないようにする。DB schema 19を維持する。

### 2026-12-17 ChatGPT：複数品番の貼り付け登録（PR #134）

- 案件の「概要・品番」→「品番だけ（見積なし）」に「複数品番を貼り付け…」を追加。Excelの品番1列、または品番・品名の2列を最大500件まで貼り付け、対象案件と追加予定を確認して登録する。
- 変更は `SalesProjectsForm.cs`、`ProjectPartImportForm.cs`、`AnkenDb.Customers.cs`、`AnkenDb.ProjectPartImport.cs`、`ProjectPartImportTests.cs`、`ui-smoke.ps1`、`PROJECT_HIERARCHY.md`、`STATUS.md`、`GAP_ANALYSIS.md`、`COLLABORATION.md`。
- Linux、.NET SDK 8.0.428、社内テンプレートなし。変更前773件中760成功・13失敗・0スキップ、変更後780件中767成功・13失敗・0スキップ。既存の成否は全件一致。追加7件成功。失敗13件は社内テンプレート関連。Releaseビルド成功（既存警告5件）。
- 会社PCのExcelからの貼り付けと画面操作は未確認。Windows CIでは固定したダミー案件から貼り付け画面を開く操作を確認する。
- 既存の品番だけの行と、見積に関連する品番も登録済みとして一覧に出す。DBの案件ID・版と重複状態を登録直前に再照合し、トランザクションで一括保存する。見積・フォルダ・DB schema 19は維持する。

### 2026-12-17 ChatGPT：手動AI相談の定型文（PR #133）

- 自由相談・案件の相談準備・保存済み記憶から開く手動AI相談に「定型文…」を追加。標準3件に加え、自分の文面を名前付きで登録・編集・削除できる。選んだ文面は入力済みの相談内容の末尾に加える。
- 変更は `ManualAiForm.cs`、`PromptPresetsForm.cs`、`ProjectConsultationForm.cs`、`ProjectMemoryForm.cs`、`AnkenDb.PromptPresets.cs`、`PromptPresetTests.cs`、`ui-smoke.ps1`、`PHASE0_AI_FEASIBILITY.md`、`STATUS.md`、`GAP_ANALYSIS.md`、`COLLABORATION.md`。
- Linux、.NET SDK 8.0.428、社内テンプレートなし。変更前770件中757成功・13失敗・0スキップ、変更後773件中760成功・13失敗・0スキップ。既存の成否は一致し、新規3件は成功。失敗13件は社内テンプレート関連、Releaseビルド成功。
- Windows実機の登録・編集・クリップボード操作は未確認。Windows CIでは手動AI相談から定型文画面を開く操作を確認する。
- 登録内容はDBの既存の設定に保存する。古い版からの編集・削除を拒否する。参考情報・回答・コピー承認は定型文に含めない。既存の手動コピー確認、相談記録の形式1、DB schema 19を維持する。

### 2026-12-17 ChatGPT：控え・検査・復元を途中で中止（PR #132）

- 「データ一式の控え・復元」で、手動の控え作成・整合性検査・別フォルダ復元の処理段階を表示し、中止を受け付ける。中止後も稼働元のデータと完成済みの控えが使える。
- 変更は `WorkspaceBackup.cs`、`DocumentStoreFiles.cs`、`LocalDocumentStore.Backup.cs`、`LocalDocumentStore.cs`、`Background.cs`、`WorkspaceBackupForm.cs`、`WorkspaceBackupTests.cs`、`WORKSPACE_BACKUP.md`、`STATUS.md`、`GAP_ANALYSIS.md`、`COLLABORATION.md`。
- Linux、.NET SDK 8.0.428、社内テンプレートなし。変更前767件中754成功・13失敗・0スキップ。変更後770件中757成功・13失敗・0スキップ。既存の成否は全件一致。失敗13件は社内テンプレート関連。バックアップ関連28件は全成功。Releaseビルド成功、既存警告5件。
- 中止は協調式。ファイルのコピー・ハッシュ計算中と検証の区切りで止め、確定のフォルダ名変更が済んだ場合は成功として扱う。SQLiteの処理やOSの同期書き込みを待つ場合がある。目録の形式1とDBのschema 19は維持する。
- Windows実機とUSB・ネットワーク上の大きなデータを使った中止操作は未確認。通常のWindows CIは画面の起動とCoreテストを確認する。

### 2026-12-17 ChatGPT：調達先別の見積催促（PR #131）

- 「進捗・催促」→「調達先別にまとめる…」で調達先を選び、既存の催促候補を品番・品名・依頼日・回答期限つきで1通にまとめる。確認した宛先と文面が今の記録に一致するときだけ、Outlookの下書きを開く。
- 変更は `SupplierReminderDraft.cs`、`SupplierReminderForm.cs`、`ProjectProgressForm.cs`、`ProjectProgressTests.cs`、`ui-smoke.ps1`、`CiSeed/Program.cs`、`PROJECT_PROGRESS.md`、`STATUS.md`、`GAP_ANALYSIS.md`、`COLLABORATION.md`。
- Linux、.NET SDK 8.0.428、社内テンプレートなし。変更前の再実行は765件中752成功・13失敗・0スキップ。変更後767件中754成功・13失敗・0スキップ。既存765件の成否は一致し、追加2件は成功。失敗13件は社内テンプレート関連。初回の変更前実行でメール追跡の既存1件が一時的に失敗したが再実行と変更後は成功。Releaseビルド成功（既存警告5件）。
- Windows実機のOutlookで下書きを開く・編集する・送信する操作は未確認。CIではダミー案件からプレビュー画面を開くところまでを対象とする。
- 集約範囲は選択中の営業案件だけ。調達先マスターIDで集約し、候補判定は既存 `CanRemind` を使う。CC・添付は初期追加しない。送信は本人がOutlookで行う。品番別の送信記録やメール追跡の登録は、下書きを開いた時点では行わない。DBはschema 19のまま。

### 2026-12-17 ChatGPT：別案件の記憶を相談準備へ（PR #130）

- 案件の「相談準備」から、同じ得意先の別案件の記憶を語で検索し、本文と根拠メモを見て最大5件を選べる。手動相談文に参照元案件名・ID、記憶ID・版・状態・期限、本文・根拠メモを記載する。
- 変更は `ConsultationMemoryDialog.cs`、`ProjectConsultationForm.cs`、`LocalDocumentStore.MemorySearch.cs`、`LocalDocumentStore.Consultation.cs`、`ui-smoke.ps1`、`MemorySearchTests.cs`、`PROJECT_CONSULTATION.md`、`MEMORY_SEARCH.md`、`STATUS.md`、`GAP_ANALYSIS.md`、`COLLABORATION.md`。
- Linux、.NET SDK 8.0.428、社内テンプレートなし。変更前763件中750成功・13失敗・0スキップ。変更後765件中752成功・13失敗・0スキップ。既存の成否は全件一致。追加の2件は成功。失敗13件は社内テンプレート関連。Releaseのソリューションビルド成功、既存警告5件。
- Windows実機での検索ダイアログの操作、表示、コピー対象の確認は未実施。
- 得意先未設定・別得意先・現在案件は検索対象外。撤回・失効・期限切れを除く。相談文の作成時に得意先・最新版・有効期限を再照合する。保存済み相談の書式とDBスキーマ19はそのまま。外部への送信操作は本人が行う。

### 2026-12-17 ChatGPT：ドライブ直下の営業案件フォルダ（PR #129）

- 案件フォルダの作成・追加・表示で、Work space が `D:\` などのドライブ直下の場合もそのルートを基準に絶対パスを求める。#119・#127 の変更は main で確認済み。
- 変更は `ProjectFolders.cs`、`ProjectFolderTests.cs`、`PROJECT_FOLDERS.md`、`STATUS.md`、`COLLABORATION.md`。
- Linux、.NET SDK 8.0.428、社内テンプレートなし。Core は修正前762件中749成功・13失敗・0スキップ、修正後763件中750成功・13失敗・0スキップ。既存テストの成否は全件一致し、失敗13件はテンプレート関連。追加テストは修正前に失敗、修正後に成功。テンプレートなしの検証モードでソリューションのReleaseビルド成功。
- Windows実機ではドライブ直下を設定した検証用環境で「フォルダを作る」「フォルダを足す」「フォルダを開く」の操作が未確認。
- `FullPath` と `CheckNoLinks` で末尾に区切りのある Work space のパスを共用する。どちらも Work space 自体を指定先として拒否する。保存済みの相対パスと DB スキーマ19を維持する。

> **2026-12-17 ChatGPTのセッション引き継ぎ**
> - `main` は `4c12fd5`。単独品番と親案件を選ぶ登録（[#52](https://github.com/s1-1985/anken-desk/pull/52)）と、案件の確認事項・期限切れのホーム表示（[#126](https://github.com/s1-1985/anken-desk/pull/126)、DB schema 19）はマージ済み。
> - 開いているのは、Explorerでの変更の点検（[#119](https://github.com/s1-1985/anken-desk/pull/119)）と、そのレビュー指摘4件の修正（[#127](https://github.com/s1-1985/anken-desk/pull/127)、#119ブランチ向けのドラフト）。再開時は両PRの状態と向き先を照合する。#119が先にマージされていたら、#127の修正がmainに入るようbaseを確認する。
> - #126と#127のGitHub Actions `windows-check` は成功。画面キャプチャの目視とWindows実機の操作は、このセッションでは未確認。#126は「確認事項」タブと期限切れのホーム表示、#127は下段一覧から「選んだファイルの場所を開く」操作が確認対象。
> - 再開時は最新の `main`、開いているPRの本文と変更ファイル、引き継ぎ記録を照合する。フォルダ点検の変更は #119・#127 の差分を確認してから扱う。
> - 今回の変更は `COLLABORATION.md` と `STATUS.md` の記録。アプリのビルドとCoreテストの再実行は省略した。

### 2026-12-16 Claude：#119へのCodexの指摘4件を直す

- 4件とも、コードを読んで実際に起きることを確かめた。3件はテストで再現し、直す前の`FolderAudit.cs`では3件とも失敗、直した後は成功する。
  1. 登録フォルダより上（得意先・種別のフォルダなど）のリンク：`LinkBetween`で品番フォルダからWork spaceの手前までをさかのぼって調べ、見つけたら走査しない。
  2. 下の一覧で選んで「場所を開く」：フォーカスではなく、最後に選んだ一覧（`_lastGrid`）で判定する。画面の操作なのでテストは無い。
  3. Work spaceがドライブ直下：`Normalize`がドライブ直下では区切りを残す。`IsUnder`・`Relative`も合わせた。
  4. 大文字・小文字だけの名前の変更：一致した組でも綴りが違えば「名前・場所が変わった」として出す。
- 変更：`FolderAudit.cs`、`FolderAuditForm.cs`、`FolderAuditTests.cs`（3件追加）、`FOLDER_AUDIT.md`。
- 検証：このコンテナのCoreテスト762件中749件成功（失敗13件は既知のテンプレート関連）。Appはビルドが通る。Windows実機は未確認。
- `ProjectFolders.CheckNoLinks`にも、ドライブ直下で同じ正規化の問題がある。今回は触っていない。

### 2026-12-15 Claude：フォルダの点検（DECISIONS 18）

- Core：`FolderAudit.cs`。`Scan`（読むだけ）、`Diff`（大きさ＋更新日時が1対1で一致する組だけを「名前・場所が変わった」とする）、`Suggest`（名前の語→15個のフォルダ）、`MoveMisplaced`（品番フォルダ直下→15個のどれか。上書きせず「 (2)」、点検後に変わったファイルは断る、途中のリンクは`ProjectFolders.CheckNoLinks`で断る）、`Load`/`Save`（`folder-audit.json`、一時ファイルから置換）、`ReplacePath`。
- App：`FolderAuditForm`（左メニュー「登録・管理」）。`ui-smoke.ps1`の画面一覧にも追加。
- DB変更なし。Yasuの回答：対象は「置き場所の誤り」「前回からの増減」、点検はボタンを押したときだけ。改名候補と営業案件フォルダは対象外。
- 検証：このコンテナのCoreテスト 738件中725件成功（失敗13件は既知のテンプレート関連、mainと成否一致。新規5件）。上書きしない・点検後の変更を断る処理を外すとテストが失敗することを確認。Monoで点検・差分表示・行き先の選択・確認後の移動・基準の更新を操作。実機は未確認。
### 2026-12-15 Claude：セッションの区切り（次のセッションへの引き継ぎ）

Yasuの指示で、このセッション（12月6日から続いたもの）の作業をここで止める。次のセッションは、まず本節と開いているPRを確認する。

- **PRの状態（2026-12-15 11:10ごろ）**：#116・#117・#118・#126（#125の出し直し、確認事項、schema 19）はmainにマージ済み。開いているのは **#119（Explorerでの変更の点検）だけ**。#126のマージで文書が衝突したので、mainを取り込んで解いた。
  - #126のWindows CIの画面写真は未確認。次のセッションで確かめる：案件画面の「確認事項」タブ、`41b-期限切れの確認事項`、1366×768、「ホームの表示」の帯の名前が切れないか、太字の状態欄が描かれているか（Monoでは描かれなかった）。
  - **#119にCodexの指摘が4件（P2）あり、未対応。**次のセッションで確かめて直す：(1) `FolderAudit.cs` 登録フォルダより上（Work space直下〜品番フォルダの間）のジャンクション・リンクを調べずに走査する（PR #80で営業案件フォルダに入れた`CheckNoLinks`と同じ確認が要る）、(2) `FolderAuditForm.cs` 下の一覧で選んで「場所を開く」を押すと、上の一覧の行を開いてしまう（フォーカスで判定しているため）、(3) Work spaceがドライブ直下（`D:\`）だと、正規化で`D:`になり相対パス扱いになる、(4) 大文字・小文字だけの名前の変更を見逃す。
  - 教訓：積み重ねたPR（baseが別のPRのブランチ）は、下のPRがマージされたらすぐbaseをmainに付け替える。付け替える前に上のPRがマージされると、変更がmainに届かない（#125で起きた）。
- **マージのたびに**：残りのPRは文書（STATUS・README・COLLABORATION・GAP_ANALYSIS）の先頭への追記で衝突する。mainを取り込み、GAP_ANALYSISの表の行が重複していないか確かめてからプッシュする（過去に07・08が重複した）。
- **schema**：main 17 → #117 で 18 → #125 で 19。次にschemaを上げる人は20にし、テストの`user_version`の期待値（CostScenario・Knowledge・MailThreadCandidate・ProjectClosure・ProjectFolder・ProjectHierarchy・ProjectPolicy・ProjectQuestion・WorkspaceBackup）と`WorkspaceBackup.CheckSchema`も直す。
- **Yasuの返事待ち**：
  - 古い版のアプリのフォルダが消せない件。リソースモニターで掴んでいるプログラムを調べる手順と、再起動してから消す方法を伝えた。エラーの文言を待っている。業務データの `%LOCALAPPDATA%\AnkenDesk` は消さないよう伝えた。
  - 試用版zip（main＋#116〜#119、テンプレートなし）の動作の感想。
  - #125で私が決めたこと（削除なしで「不要」にする、期限切れは翌日から、完了案件はホームに出さない）への可否。
- **次の候補（未着手）**：DECISIONS 07の次の段階（他の案件の記憶を相談準備へ渡す）、DECISIONS 26の型費・試作費の試算（計算式をYasuに聞く必要あり）。どちらもYasuの指示を待ってから着手する。
- **使用量について**：Yasuがキャンペーンのクレジットの扱いを確認中。セッションの記録では `isUsingOverage: false`（超過の従量課金には切り替わっていない）だった。確認が済むまで、予約による自動の見直し（send_later）は入れない。

### 2026-12-15 Claude：営業案件の確認事項（DECISIONS 12の非AI部分、schema 19）

- Core：`ProjectQuestion.cs`（`ProjectQuestion`・`ProjectQuestionInput`・`ProjectQuestionState`）、`AnkenDb.Questions.cs`（追加・直す・案件ごとの一覧・期限切れの一覧）。直すときは`expectedRevision`で古い画面からの上書きを拒否する。回答済みには回答と回答日が必須。
- DB：schema 18→19。`sales_project_question`を追加するだけ。PR #117（schema 18）の上に積んだ。テストの`user_version`の期待値も19に直した（次にschemaを上げる人も同じ箇所を直す）。
- App：`ProjectQuestionsForm`（案件画面の「確認事項」タブ、`IProjectScopedView`）、`OverdueQuestionsForm`（ホームの帯から開く一覧）。ホームの帯は新設せず「営業案件の期限」の帯にまとめた（`HomeBands`の表示名を変えた。キーは同じ）。
- Windows CI：`CiSeed`に案件A・Bの確認事項（期限超過・本日・期限なし・回答済み・不要）を入れ、`ui-smoke.ps1`にホームの「確認事項を見る」を足した。案件画面のタブは固定した案件Aで全部開く。
- 検証：このコンテナのCoreテスト 751件中738件成功（失敗13件は既知のテンプレート関連、#117と成否一致、新しい5件は成功）。Monoで追加・回答済み・確認・絞り込み・期限切れ一覧・案件画面のタブを操作。Windows実機は未確認。
### 2026-12-15 Claude：相談準備に共通知識を渡す（DECISIONS 27の続き）

- Core：`AnkenDb.KnowledgeForConsultation(IReadOnlyDictionary<Guid,int>)`（選んだ版と一致しない・廃止・6件以上は断る）。`LocalDocumentStore.BuildProjectConsultationContext`に`IReadOnlyList<KnowledgeEntry>? knowledge`を取る多重定義を追加（null＝節を出さない）。既存の多重定義はnullで転送するので、呼び出し側の変更は不要。
- App：`ProjectConsultationForm`に4列目の`_knowledge`。読み直し時に廃止を除いた一覧を出す。
- DB変更なし。PR #117の上に積んだ（#117を先にマージすること）。
- 検証：このコンテナのCoreテスト 740件中727件成功（失敗13件は既知のテンプレート関連、既存の成否は一致）。廃止の判定を外すとテストが失敗することを確認。画面はWindows CIの写真で確かめる。実機は未確認。
- 未着手：案件と知識の関連付け（多対多の表が要る＝schema変更）、資料保管庫の受領IDとのひも付け。

### 2026-12-15 Claude：共通知識ライブラリ（DECISIONS 27、schema 18）

- Core：`Knowledge.cs`（`KnowledgeEntry`・`KnowledgeInput`）、`AnkenDb.Knowledge.cs`（追加・改訂・廃止・一覧・版の履歴）。改訂は`expectedRevision`で古い版からの上書きを拒否し、理由を必須にした。
- DB：schema 17→18。`knowledge_entry`と`knowledge_revision`を追加するだけ。**次にschemaを上げる人は**、テストの`user_version`の期待値（CostScenario・MailThreadCandidate・ProjectClosure・ProjectFolder・ProjectHierarchy・ProjectPolicy・WorkspaceBackupの各テスト）と`WorkspaceBackup.CheckSchema`の範囲を一緒に直すこと。
- App：`KnowledgeForm`（`ILeaveConfirm`対応）。一覧の選択を変えるときの確認は、選択変更の最中に行を選び直すと例外になるため`BeginInvoke`で後から戻し、確認が二重に出ないよう`_reselecting`で抑えている。
- Windows CI：`ui-smoke.ps1`の画面一覧に追加し、`CiSeed`にダミーの知識3件（期限切れ・30日以内・版2）を入れた。
- 次の段階（未着手）：案件画面・相談準備から知識を選んで渡す、資料保管庫の受領IDとのひも付け（`source_receipt_id`列は用意済み）。
- 検証：このコンテナのCoreテスト 737件中724件成功（失敗13件は既知のテンプレート関連、mainと成否一致）。Monoで登録・改訂・履歴・確認・廃止・絞り込みを操作。Windows実機は未確認。
### 2026-12-15 Claude：追跡中の会話への返信（DECISIONS 08の一部）

- Yasuの指示：「ひとまずclaudecodeではなくここで作業を続ける。どんどん進めて」（2026-12-15）。#86〜#115の記録を読んでから着手した。
- やったこと：`OutlookInbox.OpenReply(MailWatch, replyAll)`（`OutlookInbox.Reply.cs`）。登録ストアの受信トレイを新しい順にたどり、会話IDが同じ最新のメールに `Reply`/`ReplyAll` して `Display` する。送らない。下書きを開いたら、自分で起動したOutlookでも閉じない（`_keepOpen`）。`MailTrackingForm` にボタン2つ、ボタン行を `AutoSize` に。
- 変えていないもの：DB、追跡の範囲と保存、送信の仕組み（`OutlookMailGateway`）。
- 検証：ビルドとCoreテスト（733件中720成功、失敗はテンプレート関連13件）。Outlookの動きは未確認。
- 次の担当への注意：返信の元を探す範囲は追跡と同じ（既定の受信トレイだけ）。振り分け先のフォルダにも広げるなら、追跡の範囲と一緒に変える。
### 2026-12-15 Claude：案件をまたいで記憶・判断を探す

- 変更：Core `LocalDocumentStore.MemorySearch.cs`（新規。`SearchProjectMemory`）、App `SearchForm.cs`（結果を「見積・品番」「案件の記憶・判断」の2タブに分けた）。テスト `MemorySearchTests`。
- 注意：検索は記憶の最新の版だけを見る。撤回・失効・期限切れは既定で除き、含めるときは状態欄に文字で示す。他の案件の記憶を相談準備へ渡す機能は、範囲の決定（DECISIONS 07「関連情報のみ」）を待って作っていない。
- 本ファイル・STATUS.md・README.md は先頭の追記で、開いているPRと衝突しうる。

### 2026-12-15 Claude：自由相談を保存し、後から案件に紐付ける

- 変更：Core `FreeConsultationRecord.cs`・`LocalDocumentStore.FreeConsultations.cs`（新規）、`LocalDocumentStore.ConsultationHistory.cs`（案件の相談を書く処理を `WriteProjectConsultation` に切り出し）、`LocalDocumentStore.Backup.cs`。App `ManualAiForm.cs`・`FreeConsultationLinkDialog.cs`（新規）・`MainForm.cs`（1行）。CI `AnkenDesk.CiSeed`。
- 注意：自由相談は保管庫の `自由相談記録/` に置く。`相談記録/` は案件の相談専用で、全件が案件の索引を持つ前提の検査がある。自由相談をそこへ置かないこと。紐付けは「同じ相談IDの案件の相談記録を作る」形で、自由相談の記録は消さない。
- 別セッションの小さい画面の調整とは、`ManualAiForm` の4番目のタブ以外は重ならない。本ファイル・STATUS.md・README.md は先頭の追記で衝突しうる。

### 2026-12-15 Claude：勝敗・粗利の集計「理由・教訓」の説明を折り返す

- 変更：`ResultStatsForm.cs`（理由・教訓タブの説明欄の高さ）。

### 2026-12-15 Claude：案件画面とタブを小さい画面でも確かめる

- 変更：`ui-smoke.ps1`（小さい画面でタブも写す）、`AnkenDetailForm.cs`（上段の折り返し、回答状況の幅）、`FileGalleryForm.cs`（ボタンの位置と幅）。
- 別セッションのPR #116〜#119（メール返信・知識・フォルダ点検）とは機能が重ならない。`ui-smoke.ps1` と本ファイル・STATUS.md は衝突しうる。

### 2026-12-15 Claude：小さい画面で残りの画面の右端が切れないようにする

- `CostBatchForm.BuildToolbar` と `WorkspaceExplorerForm` の上の列を `FlowLayoutPanel`（AutoSize・折り返し）にした。後者は TableLayoutPanel の1行目を AutoSize にした。
- `CostScenarioBar` は保存名・営業案件・メモの座標を詰めた（右端が約1000px）。
- `TriageForm` は説明文と件数を左右に伸縮させ、チェック3つを下付きにし、`AutoScrollMinSize` を幅900にした。説明文が1248px固定だったため、右寄せのボタンが左へ寄らなかった（`ImportMailForm` と同じ原因）。

### 2026-12-15 Claude：小さい画面で複数Lot見積とメール取込の右端が切れないようにする

- `CostMultiLotForm` の `BuildBaseStrip` と `BuildToolbar` を、`FlowLayoutPanel`（AutoSize・折り返し）にした。諸元は1項目ずつ小さなパネルに入れ、完成重量の後で改行する。見出しのラベルは、狭い画面で1行余計に取るので外した。
- `ImportMailForm` は座標を詰め、説明文を左右に伸縮させ、`AutoScrollMinSize` を `MinContentWidth`（1050）にした。説明文が1248px固定だったため、本体の中で狭く表示しても右寄せのボタンが左へ寄らなかった。

### 2026-12-14 Claude：左メニューを畳めるようにする

- `MainForm.BuildNav` は、外側のパネル（幅を切り替える）の中に、一番上のボタンとメニュー本体を置く形に変えた。保存は Core の `NavMenu`（テストは `NavMenuTests`）。
- `ui-smoke.ps1` の小さい画面の後に、畳む・広げるの確認と `seed-small-collapsed-見積の新旧比較.png` の写真を足した。

### 2026-12-14 Claude：ホームの一覧を小さい画面でも見やすくする

- `MainForm.ApplyHomeCompact` が右の本体の大きさで、タイルの高さ（説明文の表示）と一覧の固定幅の列を切り替える。境目は高さ820px・幅1150px。
- 確認は CI の `seed-small-01-ホーム要対応.png` と通常サイズの `seed-` ホームの写真。

### 2026-12-14 Claude：営業案件の概要を小さい画面で潰さない

- `SalesProjectsForm` のルートの行を「60 / 480固定 / 45 / 残り」に変え、`AutoScrollMinSize` で高さ817px未満なら縦スクロールにした。
- 確認は CI の `seed-small-02-営業案件.png` と通常サイズの写真。

### 2026-12-14 Claude：自動確認で小さい画面の写真も撮る

- **変更**：`ui-smoke.ps1` のダミーデータの回の最後で、最大化を戻して `MoveWindow` で1366×768にし、ホームと左の一覧の全画面を開いて写す（`seed-small-NN-…`）。落ちる・エラーが出るときは失敗にする。見た目の崩れは写真を見て判断する。
- **アプリ本体**：変更なし。

### 2026-12-14 Claude：資料の画面のボタン行と分類行を中身の高さにする

- **きっかけ**：`seed-40-固定した案件を開く-tabs1-4`（ボタン行の右上にスクロールバー、分類行の下に空き）。
- **変更**：`LocalDocumentsForm` の行1・行2を `SizeType.AutoSize` にし、2つの `FlowLayoutPanel` を `AutoSize`（`GrowAndShrink`、スクロールなし）にした。狭い画面では折り返して行が高くなる。
- **変えていないもの**：ボタンの処理、一覧の列。

### 2026-12-14 Claude：案件のメモのタブを画面いっぱいに広げる

- **きっかけ**：#107で足したタブの写真 `seed-42-案件を開く-tabs1-3`。
- **変更**：`NotesForm` の部品にAnchorを付け、`AutoScrollMinSize` を元の1100×720にした。一覧は下へ、本文は右と下へ、新しいメモの欄は右へ広がる。下側の欄とボタンは下に付く。
- **変えていないもの**：メモの追加・修正・削除の処理。

### 2026-12-14 Claude：過去の類似案件の一覧を画面いっぱいに広げる

- **きっかけ**：#107で足したタブの写真 `seed-42-案件を開く-tabs1-5`。
- **変更**：`SimilarForm` の説明・2つの一覧・ヒント・ボタンにAnchorを付け、`AutoScrollMinSize` を元の1180×720にした（狭いときはスクロール）。
- **自動確認**：`ui-smoke.ps1` の `Dialogs` で `tooltips_class32` を数えないようにした（#107で列見出しのツールチップが「別の窓」として出ていた。失敗にはなっていなかった）。

### 2026-12-14 Claude：自動確認でタブもすべて開く

- **変更**：`.github/scripts/ui-smoke.ps1` に `WalkTabs` を足した。見えているタブ（SysTabControl32）を `TCM_SETCURFOCUS` で順に選び、切り替わったかを `TCM_GETCURSEL` で確かめて写し、最後に元のタブへ戻す。入れ子は外側を戻したあとで回る。
- **対象**：アクションの40（固定した案件）と42（案件を開く）、画面45〜48。押すのはタブだけで、保存・送信・Outlookのボタンは押さない。
- **アプリ本体**：変更なし。

### 2026-12-14 Claude：調達先の実績の右端の列が切れるのを直す

- **きっかけ**：#105で足した `seed-43-調達先の実績-dialog1` の写真。
- **直し方**：`SupplierStatsForm` の「調達先」列を240にし、列の合計を970（一覧1008から縦スクロールバーを引いた幅以内）にした。
- **変えていないもの**：集計の中身。

### 2026-12-14 Claude：自動確認で画面の中のボタンも押す

- **変えたもの**：`.github/scripts/ui-smoke.ps1`（`-DataDir` のときだけ、5つのボタンを押して写真を撮る）、WINDOWS_CI.md。
- **選び方**：開く・読み直すだけのボタン。保存・削除・書き出し・Outlook接続・一括の催促は押さない。
- **引き継ぎ**：押すボタンを足すときは `$actions` に（画面ボタン、押すボタンの文字、写真の名前）を足す。ボタンの文字はWindowsの窓の文字で探すので、表示の文字と完全に一致させる。

### 2026-12-14 Claude：営業案件の「見積のある品番」一覧を広げる

- **きっかけ**：`seed-01-営業案件` の写真で、品番一覧が約90ピクセル（3行）しかなく、下のボタン列（`Actions()` の高さ96）に空きがあった。
- **直し方**：`SalesProjectsForm` の「見積のある品番」タブのボタン列だけ `AutoSize`（折り返し時だけ高くなる）にした。ほかのタブの `Actions()` は高さを個別に決めているので変えていない。
- **変えていないもの**：ボタン、一覧の中身と操作。

### 2026-12-14 Claude：一覧の空いたところを白にそろえる

- **きっかけ**：Windowsの自動確認の写真で、`BackgroundColor` を決めていない一覧の空き部分が既定の濃い灰色（`SystemColors.AppWorkspace`）だった。決めてある一覧は白で、画面ごとに見た目がばらばらだった。
- **直し方**：`UiStyle.Apply` の `Load` で画面内の `DataGridView` をたどり、既定色のものだけ白にする。あとから足される一覧にも効くよう `ControlAdded` でも同じことをする。
- **変えていないもの**：色を決めてある一覧、行・見出しの色、一覧の中身と操作。

### 2026-12-14 Claude：見積書メール取り込みの一覧の見出しが切れるのを直す

- **きっかけ**：Windowsの自動確認の写真（`09-見積書メールを品番へ取り込む`）で、見出しの文字が上下に切れていた。
- **直し方**：`ImportMailForm` の `DataGridView` に `ColumnHeadersHeightSizeMode = AutoSize` を足した。アプリ内の `DataGridView` でこれが抜けていたのはこの画面だけ（他の7か所は設定済み）。
- **変えていないもの**：Outlookから受信箱を読む処理、取り込みの処理。

### 2026-12-14 Claude：調達先マスターの「得意分野」の説明が切れるのを直す

- **きっかけ**：ダミーデータでの自動確認（#99）の写真で見つけた。説明が幅500のラベルに収まらず末尾が切れていた。
- **直し方**：`SuppliersForm.AddField` にラベルの高さを渡せるようにし、得意分野だけ2行（高さ48）にした。下のボタンと一覧を24ピクセル下げ・伸ばした。
- **変えていないもの**：各欄の保存・追加・更新・削除の働き。

### 2026-12-14 Claude：ファイル管理（二重Explorer）の左の欄が狭いのを直す

- **きっかけ**：ダミーデータでの自動確認（#99）の写真で見つけた。1920×1080で案件・フォルダの欄が約110ピクセルで、名前が切れていた。
- **原因と直し方**：`WorkspaceExplorerForm` がSplitContainerの作成時（幅が小さい時点）に `SplitterDistance` を決め、`FixedPanel.Panel1` のため狭いまま残っていた。十分な幅になった最初の `SizeChanged` で一度だけ決める `SetSplitterWhenSized` に変えた。
- **変えていないもの**：欄の中身・ボタン・D&D。

### 2026-12-14 Claude：自動確認でダミーデータの画面も写す

- **きっかけ**：Yasuの「どんどん進めていこう」と、先の「クラウドで回帰的確認・改善を」（2026-12-14）。空のデータの画面だけでは、一覧や帯に中身があるときの表示崩れを見逃すため（Claudeの判断）。
- **変えたもの**：`tools/AnkenDesk.CiSeed`（新規、net8.0、Coreを参照。slnには入れない）、`ui-smoke.ps1` に `-DataDir` と `-Prefix`、`windows-check.yml` にダミーデータ作成と2回目の画面確認。
- **変えていないもの**：アプリ本体・Core・テスト。
- **引き継ぎ**：写真は `seed-` で始まる名前で記録に出る（取り出し方はWINDOWS_CI.md）。ダミーデータに足したいものがあれば `Program.cs` に足す。

### 2026-12-14 Claude：ホームの帯の並び順（DECISIONS 28の一部）

- **きっかけ**：Yasuの「どんどん進めていこう」（2026-12-14）。HOME_BANDS.mdの後続にあった並び替えを選んだ（Claudeの判断）。
- **変えたもの**：Core `HomeBands.Order` / `StoreOrder` / `SetOrder` / `Label`、App `HomeBandsForm`（チェック付きの一覧と「上へ」「下へ」）、`MainForm.ApplyBandOrder`（帯の行ごと入れ替える。Reloadのたびに確かめ、変わったときだけ並べ直す）。
- **変えていないもの**：帯の中身、タイル・タブ・一覧、DBのスキーマ（設定表に1キー）。
- **検証（Claude環境）**：Coreテスト730件中717成功・13失敗（テンプレート関連）。Appはコンパイル。WindowsはActionsで画面を確かめる。
- **Windowsで見つけたこと**：最初の版は起動時に落ちた（同じ表のRowStyleを別の行へ入れ直していた）。行の高さは行の位置に置いたまま、帯ごとの参照先を付け替える形に直した。あわせて、画面の起動確認で本体の窓が出ないときは、.NETがイベントログに残した例外を記録に出すようにした。

### 2026-12-14 Claude：今の保存先が深すぎるときに起動時に知らせる

- **きっかけ**：Yasuの「どんどん進めていこう」（2026-12-14）。#96では、すでに深い保存先を使っている人は案件フォルダを作るまで気づかない点が残ったため（Claudeの判断）。
- **変えたもの**：App `MainForm.StartupWork`（通常の起動のときだけ `WarnIfWorkspaceTooDeep`。同じ保存先では一度だけ）、`SettingsForm.Save`（深すぎて止めるのは保存先を変えたときだけ）。
- **変えていないもの**：Core、DBのスキーマ（設定表に1キー足すだけ）、自動起動・トレイの動き（その場合は案内を出さない）。
- **検証（Claude環境）**：Coreテスト728件中715成功・13失敗（テンプレート関連）。Appはコンパイル。案内が出る場面はWindowsの実機で確かめる必要がある。

### 2026-12-14 Claude：保存先の深さを先に確かめる

- **きっかけ**：Yasuの「どんどん進めていこう」（2026-12-14）。Windowsの自動確認で、資料保管庫の長さ上限（案件フォルダ170字）に深い保存先が当たると、案件フォルダを作るときに初めて失敗するとわかったため（Claudeの判断）。
- **変えたもの**：Core `WorkspacePathLimit`（上限の計算をまとめた。保存先は89字まで）、`LocalDocumentStore.EnsureProject` は同じ値を使う、`WorkspaceBackup.Restore` は深すぎる復元先をコピー前に止める。App：設定画面の保存と、控えの画面の復元で、先に確かめて理由を出す。
- **変えていないもの**：上限そのもの（170字）、DB、すでに作った案件フォルダ。保存先が今89字を超えている利用者は、案件フォルダを作るまで気づかない点は残る（設定を開いて保存すると知らされる）。
- **検証（Claude環境）**：Coreテスト728件中715成功・13失敗（テンプレート関連）。Appはコンパイル。WindowsはActionsで確認する。
- **Windowsで見つけたこと**：既存テスト1件（相談履歴の控え・復元）の復元先がWindowsの一時フォルダで91字になり、新しい確認に当たった。テストの復元フォルダ名を短くした（アプリの動きは変えていない）。

### 2026-12-14 Claude：Windowsでの自動確認（GitHub Actions）

- **きっかけ**：Yasuの「クラウドで回帰的確認・改善を行なってくれ」（2026-12-14）。
- **変えたもの**：`.github/workflows/windows-check.yml` と `.github/scripts/` の3つのスクリプト、Core csprojのテンプレート確認に `AllowMissingQuoteRequestTemplate` の条件、テストの `TempDir` の後片付けのやり直し。
- **わかったこと**：Windowsではテストの一時フォルダが長く、資料保管庫の長さ上限（170文字）に当たる。実運用でも、保管先や復元先を深い場所にすると同じ上限に当たりうる。
- **引き継ぎ**：PRを出したらActionsの結果と画面の写真を確かめる（WINDOWS_CI.md）。Outlook・トレイ・自動起動・二重起動は実機の確認が残る。

### 2026-12-14 Claude：ホームの帯を出す・出さない（DECISIONS 28の一部）

- **きっかけ**：Yasuの「進めて」（2026-12-14）。今日だけでホームの帯が増え（新着のメール・控えの催促）、一覧が狭くなるため、DECISIONS 28の「表示項目のカスタマイズ」のうち帯のON/OFFを選んだ（Claudeの判断）。
- **変えたもの**：Core `HomeBands`（設定キー4つ、`"0"`だけが非表示）、App `HomeBandsForm`、設定画面の「ホームの表示…」ボタン、MainFormの4つのReloadで設定を見る。
- **触っていないもの**：帯の中身・並び・タイル・タブ。DBのスキーマは変えていない（設定表を使う）。
- **引き継ぎ**：並び替えは後続。Windows実機は未確認（HOME_BANDS.md）。

### 2026-12-14 Claude：理由・教訓の一覧から案件画面を開く（DECISIONS 14の一部）

- **きっかけ**：Yasuの「続けて」（2026-12-14）。PROJECT_CLOSURE.mdの後続にあった導線を選んだ（Claudeの判断）。
- **やったこと**：App：`AppServices.NavigateToSalesProject`、`MainForm`（案件画面の概要・品番を開く）、`ResultStatsForm`（「選んだ案件を開く」ボタンとEnter）。
- **変えていないもの**：DB、Core、ダブルクリックの全文表示。
- **検証（Claude環境）**：Coreテスト721件中708成功・13失敗（テンプレート関連）。Appはコンパイルのみ。

### 2026-12-14 Claude：2026-12-14にマージした分のWindows確認を1枚にまとめた

- **きっかけ**：Yasuの「続けて」（2026-12-14）。#82〜#91が実機未確認のまま積み上がったため、確認の順番を先にまとめた（Claudeの判断）。
- **やったこと**：[WINDOWS_CHECK_2026-12-14.md](WINDOWS_CHECK_2026-12-14.md) を追加。コードは変えていない。
- **次の担当への注意**：Yasuが実機で止まった「順」を知らせてきたら、表のPRから原因を探す。

### 2026-12-14 Claude：相談準備に、同じ得意先の過去の教訓を入れる（DECISIONS 14の一部）

- **きっかけ**：Yasuの「全て許可するから進めて」（2026-12-14）。GAPの14の残り「相談準備での呼び出し」を選んだ（Claudeの判断）。
- **やったこと**：Core：`ProjectLessons.ForConsultation`（同じ得意先だけ、新しい順に最大10件）、`ProjectLesson.CustomerId`、`BuildProjectConsultationContext` に教訓を渡す版（別の得意先が混じれば断る）、`ListProjectProgress` が得意先も読む。App：`ProjectConsultationForm` にチェック1つ（初期値OFF）。
- **変えていないもの**：DB（版17のまま）、案件画面・完了ダイアログの「過去の教訓」の範囲、32000文字の上限。
- **検証（Claude環境）**：Coreテスト721件中708成功・13失敗（テンプレート関連）。Appはコンパイルのみ。
- **次の担当への注意**：相談文は外部AIへ貼るため、ほかの得意先の教訓は入れていない。広げるのはYasuの指示があってから。

### 2026-12-14 Claude：Windowsにサインインしたときの自動起動（DECISIONS 24の一部）

- **きっかけ**：Yasuの「全て許可するから進めて」（2026-12-14）。トレイ常駐・定期的な追跡を、PCを立ち上げただけで動かせるよう、残っていた自動起動を選んだ（Claudeの判断）。
- **やったこと**：Core：`AutoStart`。App：`AutoStartRegistry`（HKCUのRunへの登録・解除）、`Program`（`--startup` を取り除いてから `--data-dir` を解釈）、`MainForm`（トレイにしまう処理を分け、起動時にも使う）、`SettingsForm`（チェック1つ、CC見出しの位置の修正）、`AppServices`。
- **変えていないもの**：DB（版17のまま）、`DataDirectoryArguments` の受け付ける形、メール追跡・控えの処理、二重起動の防止。
- **検証（Claude環境）**：Coreテスト719件中706成功・13失敗（テンプレート関連）。Appはコンパイルのみ。
- **次の担当への注意**：`--startup` は `DataDirectoryArguments.Resolve` の前に必ず取り除く（Resolveは知らない引数で止まる）。登録の状態はDBに持たず、レジストリを読む。

### 2026-12-14 Claude：相談準備に、案件の戦略・方針と制約・前提を入れる（DECISIONS 21・10の一部）

- **きっかけ**：Yasuの「入れていいよ」（2026-12-14。戦略・制約を外部AIへの相談文に入れてよいかへの答え）。
- **やったこと**：Core：`BuildProjectConsultationContext` に戦略・制約を含めるかの引数を足した版（従来の版は含めないまま）。`ListProjectProgress` が戦略・制約も読む。App：`ProjectConsultationForm` にチェック2つ（初期値OFF、読み直しで外す）。
- **変えていないもの**：DB（版17のまま）、相談文のほかの内容、32000文字の上限。
- **検証（Claude環境）**：Coreテスト715件中702成功・13失敗（テンプレート関連）。Appはコンパイルのみ。
- **次の担当への注意**：戦略は本人の方針であり、合意・決定済みの事実として扱わない旨を相談文に入れている。外さないこと。

### 2026-12-14 Claude：データ一式の控えの催促と、起動時の自動の控え（DECISIONS 29の一部）

- **きっかけ**：Yasuの「全て許可するから進めて」（2026-12-14）。控えの仕組みはあるが、作るのを忘れると意味がないため選んだ（Claudeの判断）。
- **やったこと**：Core：`BackupReminder`。App：`WorkspaceBackupForm`（最後の控え・間隔・自動の控えの設定、成功時の記録、メール追跡中は断る）、`MainForm`（ホームの帯、起動時の自動の控え→メール追跡の順）、`AppServices`（設定3つ）。
- **変えていないもの**：DB（版17のまま）、`WorkspaceBackup` の形式・検証・復元、メール追跡の処理。
- **検証（Claude環境）**：Coreテスト713件中700成功・13失敗（テンプレート関連）。Appはコンパイルのみ。
- **次の担当への注意**：
  - 古い控えの自動削除は入れていない。入れるときは確認画面を挟む（CLAUDE.mdの「取り消せない操作」）。
  - 自動の控えは起動直後に待ち画面で行う。控えの間はDBをIMMEDIATEで固定するので、裏スレッドで画面と並行させない。

### 2026-12-14 Claude：資料の保管庫の中断再開と使用中の待ち合わせ（PR #82へのレビュー指摘）

- やったこと：`LocalDocumentStore.Receive` は、保全中のフォルダに `document.json` が無い（コピーの途中で止まった）とき、同じIDで同じ元ファイルなら `DiscardUnfinishedCopy` で途中の写しを捨ててコピーし直す。`DocumentStoreFiles.Lock` は使用中なら100msごとに取り直し、`LocalDocumentStore.LockWait`（既定15秒）を過ぎたら使用中と伝える。
- 変えていないもの：`Recover()` は従来どおり、未完了のコピーを消さずに報告する。DB・保管庫の形式。
- 検証：Coreテスト701件中688成功（失敗はテンプレート関連13件、既存の成否は一致）。Windows実機は未確認。
- 次の担当への注意：画面のスレッドから保管庫を使う処理は、裏の処理が使用中なら最大15秒待つ（画面が止まって見える）。長くなるなら `Background.Run` に移す。保全中のフォルダに新しいファイルを足すときは、`DiscardUnfinishedCopy` の既知のファイル一覧にも足す。
- 並行作業：別のClaudeセッションのPR #84（定期的なメール追跡）は触っていない。このPRはCoreの保管庫だけを変えるので、#84とファイルは重ならない（文書の先頭への追記だけ衝突しうる）。

### 2026-12-14 Claude：ホームの「新着のメール」（DECISIONS 28の一部）

- **きっかけ**：Yasuの「ここで続ける」（2026-12-14）。追跡が裏で動く（#82・#84）ので、何が届いたかをホームで分かるようにした（Claudeの判断）。mainから作ったので、#84・#86とは独立してマージできる（MainFormは別の場所を触る）。
- **やったこと**：Core：`HomeNewMail`、`AnkenDb.ListTrackedMailMessageReceipts`。App：`MainForm` のホームに帯を1行。
- **変えていないもの**：DB（版17のまま。確認済みの時刻は `settings` 表）、メール追跡の処理、保管庫の形式。
- **検証（Claude環境）**：Coreテスト699件中686成功・13失敗（テンプレート関連）。Appはコンパイルのみ。
- **次の担当への注意**：
  - 新着は「受領の時刻（保管庫へ入れた時刻）」で判定する。メールの受信日時ではない。古いメールを後から追跡に加えて保存すると、それも新着になる。
  - 確認済みにするのはホームのボタンと「すべて確認済みにする」だけ。案件画面の「資料」タブを別の道で開いても確認済みにはならない。

### 2026-12-14 Claude：閉じるボタンでタスクトレイにしまう・二重起動の防止（DECISIONS 24の一部）

- **きっかけ**：Yasuの2回目の「続けて」（2026-12-14）。定期的なメール追跡（PR #84）の続きとして、トレイを選んだ（Claudeの判断）。PR #84のブランチの上に作ったので、#84の後にマージする。
- **やったこと**：Core：`TrayResident`。App：`Program`（名前付きMutexと「前に出して」のイベント）、`MainForm`（閉じるときの判断・トレイ）、`AppServices`・`SettingsForm`（設定1つ）。
- **変えていないもの**：DB（版17のまま）、メール追跡の処理。
- **検証（Claude環境）**：Coreテスト703件中690成功・13失敗（テンプレート関連）。Appはコンパイルのみ。トレイ・Mutexは動かしていない。
- **次の担当への注意**：
  - `Application.Restart` を使う所を足すときは、先に `Program.ReleaseSingleInstance()` を呼ぶ。呼ばないと、新しいプロセスが二重起動と判断して終わる。
  - 二重起動の名前はデータの置き場所から作る。別データ起動は同時に開ける。
  - Windows起動時の自動起動は未着手（PCのスタートアップを変えるため、Yasuの指示を待つ）。

### 2026-12-14 Claude：アプリを開いている間の定期的なメール追跡（DECISIONS 24の一部）

- **きっかけ**：Yasuの「続けて」（2026-12-14）。PR #83の後の作業として、#82（起動時の追跡）の続きの、アプリ全体の定期収集を選んだ（Claudeの判断）。
- **やったこと**：Core：`MailPeriodicTracking`、`MailCatchUp.Describe(result, at, label)`。App：`MainForm` の1分ごとの判定と `RunMailTracking`（起動時と共通）、`AppServices` の設定2つ、`SettingsForm` のチェックと間隔。
- **変えていないもの**：DB（版17のまま）、`MailTrackingEngine`、追跡画面の5分ごとの追跡（画面を開いている間だけ。Outlookへの接続も従来どおり）。
- **検証（Claude環境）**：Coreテスト700件中687成功・13失敗（テンプレート関連）。Appはコンパイルのみ。Mono・Windows実機での画面確認はしていない。
- **次の担当への注意**：
  - 3つの追跡（起動時・定期・追跡画面）は `MailSyncGate` で同時に動かさない。定期の判定は1分ごとで、ほかが動いていれば黙って見送る。
  - `_lastMailRun` はUIスレッドだけで読み書きする（タイマーと起動時の処理のどちらもUIスレッド）。
  - 常駐・タスクトレイ・閉じている間の収集は未着手。

### 2026-12-14 Claude：営業案件のフォルダから資料の保管庫へ取り込む（DECISIONS.md 05の続き）

- **Yasuの決定**：保管庫とフォルダのつなぎ方は「フォルダ→保管庫へ取り込み」（2026-12-14、前のセッションの質問への回答）。前のセッションが利用上限で止まったため、別のセッションが引き継いで作った。
- **やったこと**：Core：`ProjectFolderIntake`（Plan＝数えるだけ、Import＝取り込む）、`LocalDocumentStore.ListAssignmentsIncludingRemoved`。App：`LocalDocumentsForm`（案件画面の「資料」タブのときだけ）に「案件のフォルダから取り込む…」と確認画面。
- **変えていないもの**：DB（版17のまま）、保管庫の形式、手動の取り込み・自動分類、案件フォルダの作り方。
- **検証（Claude環境）**：Coreテスト697件中684成功・13失敗（テンプレート関連）。Appはコンパイルのみ。Mono・Windows実機での画面確認はしていない。
- **次の担当への注意**：
  - 取込済みの判定は「同じ元の場所・同じハッシュ」の受領記録と、この案件との関連（外したものを含む）で決める。外した関連を戻さないために `ListAssignmentsIncludingRemoved` を使う。`ListAssignments`（有効なものだけ）に置き換えない。
  - 中の案件のフォルダは親のフォルダの中にあるので、App側でほかの案件のフォルダの一覧を渡している。渡し忘れると、親の取り込みで子の資料が親に付く。

### 2026-12-14 Claude：メール追跡の起動時の追補（DECISIONS 24の一部）

- やったこと：設定「起動時に、登録した会話のメールを追跡する」（初期OFF）。MainFormの起動時に裏のSTAスレッドで `MailTrackingEngine.Sync` を1回呼び、結果を左メニュー下の通知に出す。`OutlookInbox(attachOnly: true)` は起動中のOutlookにだけつなぎ、無ければ `OutlookNotRunningException`。`MailSyncGate` で「今すぐ追跡」との同時実行を防ぐ。
- 検証：Coreテスト689件中676成功（失敗はテンプレート関連13件、既存の成否は一致）。Monoで画面の動きを確認。Windows・Outlook実機は未確認。
- 次の担当への注意：メールの同期を新しく呼ぶ場所を足すときは、`MailSyncGate.TryEnter/Exit` で囲む。PR #81（別の会話の候補）も `MailTrackingForm.Synchronize` を変えているので、後からマージする方で衝突を解く。
- 追記（PR #81の取り込み）：`Synchronize` はPR #81の形（終わったら `Reload`、候補の件数を表示）に `MailSyncGate` を足して解いた。起動時の通知 `MailCatchUp.Describe` に「別の会話の候補 N件」を足した。取り込み後のCoreテスト693件中680成功（失敗はテンプレート関連13件、成否は一致）。

### 2026-12-14 Claude：メール追跡の別会話の候補（DECISIONS.md 04）

- **Yasuの指示**：「どんどん進めてくれ」（進捗45%の報告のあと）。AIに頼らない未完了項目から、開発順序2（Outlook追跡）の04を選んだ。
- **やったこと**：
  - Core：schema 17（表 `mail_thread_candidate`）。`MailThreadMatcher`（件名の正規化・品番・差出人）、`AnkenDb.MailCandidates.cs`（記録・一覧・承認・外す・戻す）。`MailTrackingEngine.Sync` は、登録した会話以外のメールを候補として調べる（保存はしない）。`MailSyncResult.NewCandidates`。控え・復元は版11〜17。
  - App：`MailTrackingForm` に候補の一覧と3つのボタン、「外した・追加済みの候補も表示」。
- **変えていないもの**：会話の保存の仕方、取得位置の決め方（候補の記録に失敗したときだけ取得位置を進めない）、Outlook側の操作（読み取りのみ）。
- **検証（Claude環境）**：Coreテスト690件中677成功・13失敗（テンプレート関連）。Monoで画面を動かした。Windows・Outlook実機は未確認。
- **次の担当への注意**：
  - 古い版のDBを再現するテストでは、版17の表 `mail_thread_candidate` も消す（`MailThreadCandidateTests` の例）。移行は `CREATE TABLE IF NOT EXISTS` なので、消さなくても移行は通る。
  - 候補の条件を変えるときは `MailThreadMatcher` だけを変え、`MAIL_THREAD_CANDIDATES.md` の表を直す。差出人だけで候補にする変更は、Yasuに確認してから。

### 2026-12-14 Claude：営業案件のフォルダ、レビュー指摘3件の修正

- **きっかけ**：PR #79（マージ済み）へのCodexの指摘（P2×3）。Yasuの「どんどん進めて」で修正。
- **やったこと**：`ProjectFolders.CheckNoLinks`（Work spaceより下の途中のリンクを拒否。`PlanProjectFolder`・`AddProjectSubfolder` で呼ぶ。`CreateProjectFolder` は内部で計画を作り直すので同じ確認を通る）。`SalesProjectsForm.MakeFolder` は作成後に `LoadProject`。`ProjectKindsForm` は雛形の書きかけを保持し、種類の切替・追加・閉じるときに保存／破棄／取りやめを聞く。
- **検証（Claude環境）**：Coreテスト687件中674成功・13失敗（テンプレート関連）。Monoで修正前後を比較。Windows実機は未確認。
- **次の担当への注意**：
  - Work spaceの中に新しくフォルダやファイルを作る処理は、`ProjectFolders.FullPath`（外を拒否）と `CheckNoLinks`（途中のリンクを拒否）の両方を通す。既存の `DocumentStoreFiles.CheckAncestors` はドライブの根元まで確かめるので、Work spaceがOneDriveの中にあると拒否する恐れがある（推論）。案件フォルダでは使っていない。
  - 入力欄のある画面で、DBの値だけを読み直して `_active` を差し替えない。版（Revision）だけ新しくなり、古い入力値で他の画面の変更を上書きする。読み直すなら入力欄ごと。

### 2026-12-14 Claude：営業案件のフォルダと種類ごとの雛形（DECISIONS.md 05）

- **Yasuの決定**：品番の見積フォルダ（固定15個）は変えない。営業案件に種類ごとの雛形を持たせ、必要時に作る。置き場所は `Work space＼_営業案件＼会社＼案件`（中の案件は親の中）。細部は[PROJECT_FOLDERS.md](PROJECT_FOLDERS.md)の表。
- **やったこと**：
  - Core：schema 16（`project_kind.folder_template`、`sales_project.folder_path`）。`ProjectFolders`、`AnkenDb.ProjectFolders.cs`（雛形の読み書き、`PlanProjectFolder`→確認→`CreateProjectFolder`、`AddProjectSubfolder`）。控え・復元は版11〜16。
  - App：`SalesProjectsForm` の「フォルダ」行、`ProjectKindsForm` の雛形の欄（幅を500→860）。
- **変えていないもの**：品番の見積フォルダの作り方（`FolderNames.Subfolders`）、得意先・種別のフォルダ、既存のファイル。フォルダの削除・移動・改名はしない。
- **検証（Claude環境）**：Coreテスト686件中673成功・13失敗（テンプレート関連）。既存の成否は全件一致。Monoで本体から動かした（MainFormの `DpiChangedAfterParent` は試験用のコピーでだけ外した）。Windows実機は未確認。
- **次の担当への注意**：
  - **古い版のDBを再現するテストを書くときは**、版16の列 `sales_project.folder_path`・`project_kind.folder_template` も外す（`ProjectFolderTests` の例）。版を上げたら、`user_version` を確かめる既存テストの期待値も上げる。
  - `AnkenDb` の中では `Path` が `AnkenDb.Path`（DBの場所）を指す。ファイルのパスは `System.IO.Path` と書く。
  - 案件のフォルダの場所は `SalesProject.FolderPath`（相対パス）。フルパスは必ず `ProjectFolders.FullPath`（Work spaceの外を拒否）で作る。

### 2026-12-14 Claude：一覧を並べ替えると、別の行の全文が出る不具合を直した

- **きっかけ**：PR #77へのCodexの指摘（P2）。「方針の変更履歴」の見出しを押して並べ替えると、行の番号と元の一覧の順がずれ、下の欄に別の変更の全文・理由が出ていた。同じ作りが「過去の教訓」タブと、完了のダイアログの参考一覧にもあった。
- **やったこと**：3つの一覧とも、各行の `Tag` に元の記録を持たせ、選んだ行の `Tag` から読むようにした（`SalesProjectsForm`・`ProjectClosureDialog`）。
- **検証（Claude環境）**：Monoで3つの一覧を見出しの逆順に並べ替え、各行を選んで下の欄・選んだ教訓が行と一致するかを確かめた。直す前の版では9行中6行が食い違い、直した版では全行一致した。Coreテストは678件中665成功（変更なし）。Windows実機は未確認。
- **次の担当への注意**：`DataGridView` に `Rows.Add` で行を入れる一覧は、列の並べ替えが既定で有効。行から元のデータを引くときは、行の番号ではなく `Tag`（またはデータ連結）を使う。

### 2026-12-14 Claude：案件の目的・戦略・制約と変えた理由（DECISIONS.md 21）

- **Yasuの指示**：見積の件が一通り済んだら、案件管理の作り込みを進める（2026-12-14）。最初の作業としてDECISIONS.md 21を選んだ（Claudeの判断）。細部の決め事は[PROJECT_POLICY.md](PROJECT_POLICY.md)の表にある。
- **やったこと**：
  - Core：schema 15（`sales_project.strategy`・`constraint_text`、表 `sales_project_policy_change`）。`UpdateSalesProject` の戦略・制約つきの版、`AddSalesProject` の戦略・制約つきの版、`ListPolicyChanges`、`ProjectPolicy.NeedsReason`。控え・復元は版11〜15を受け付ける。
  - App：`SalesProjectsForm` の「目的・方針」行（3つの欄）、下段のタブ「方針の変更履歴」、`PolicyReasonDialog`。上段と下段の高さの割合を45:55から60:40へ。
- **変えていないもの**：既存の `AddSalesProject`・`UpdateSalesProject` の引数、目的・メモの意味、相談準備に渡す内容（目的・メモだけのまま）。
- **検証（Claude環境）**：Coreテスト678件中665成功・13失敗（テンプレート関連）。既存の成否は全件一致。Monoで本体から動かした（MainFormの `DpiChangedAfterParent` は試験用のコピーでだけ外した）。Windows実機は未確認。
- **次の担当への注意**：
  - **古い版のDBを再現するテストを書くときは**、版15の列 `strategy`・`constraint_text` と表 `sales_project_policy_change` も外す（`ProjectPolicyTests` の例）。版を上げたら、`user_version` を確かめる既存テストの期待値も上げる。
  - `UpdateSalesProject` の中で、`$st` は `Subtree` が使う引数名。戦略の引数は `$pst`・`$pco` にした。同じコマンドで引数名が重なると、保存が例外で止まる（今回いったん起きて既存テストで見つかった）。
  - 相談準備（`BuildProjectConsultationContext`）に戦略・制約を含めるかは未決。外部へ渡す範囲が広がるので、Yasuに確認してから行う。→ 2026-12-14にYasu了承、選んだときだけ含める形で追加済み（下の新しい記録）。

### 2026-12-14 Claude：原価見積の見積へのひも付けを表示・変更（段階6）

- **Yasuの指示**：見積へのひも付けの修正を進める（承認済み）。見積の件が一通り済んだら、案件管理の作り込みへ進む。
- **やったこと**：App：`CostQuoteLink`（保存欄の「見積」の行）と `QuotePickForm`（見積を1つ選ぶ）。`CostScenarioBar` と `CostCompareForm` の上段に組み込み（高さ150→192、操作ボタンは y=138）。`_ankenId` の代入は `SetAnkenLink` に集め、表示と合わせる。「別名で保存」でも `_ankenId` を渡す。
- **変えていないもの**：DB（版14のまま）、Core。
- **検証（Claude環境）**：Coreテスト667件中654成功・13失敗（テンプレート関連）。成否は全件一致（Appだけの変更）。Monoで本体から動かした（MainFormの `DpiChangedAfterParent` は試験用のコピーでだけ外した）。Windows実機は未確認。
- **次の担当への注意**：
  - `CostCompareForm` の上段は、まだ `CostScenarioBar` と別の実装（同じ並び・同じ動き）。片方を変えたら、もう片方も合わせること。
  - 見積を選んだとき、営業案件の欄は空のときだけ入れる（別の案件が入っていれば変えない）。

### 2026-12-14 Claude：原価見積と見積詳細の連携（段階5）

- **Yasuの指示**：見積詳細から原価見積を作る・開く入口を進める（承認済み）。
- **やったこと**：
  - App：見積詳細のタブ「原価見積」（本体の中で開いたときだけ）。段階4の `ProjectCostForm` を `CostScenarioListForm` に改名し、`CostOrigin`（営業案件か見積か、品番・品名、戻るボタンの文字）で両方に使う。`ICostScenarioView.PresetProject` を `PresetNew(CostOrigin)` に変え、品番・品名・見積のひも付け（`_ankenId`）も入れる。`AppServices.NavigateToCostScenario`・`NavigateToNewCostScenario` の引数を `CostOrigin` に。`MainForm.RefreshCurrent` が見積詳細に戻ったとき `RefreshAfterReturn` を呼ぶ。
  - Core：`AnkenDb.ListCostScenariosForAnken`。
- **変えていないもの**：DB（版14のまま）、見積詳細の既存のタブ・ボタン、原価見積を左メニューから開いたときの動き。
- **検証（Claude環境）**：Coreテスト667件中654成功・13失敗（テンプレート関連）。既存の成否は全件一致（見積ごとの一覧の確かめは既存のテストに追加。絞り込みを一時的に壊すとそのテストが失敗することを確かめた）。Monoで本体から動かした（MainFormの `DpiChangedAfterParent` は試験用のコピーでだけ外した）。Windows実機は未確認。
- **次の担当への注意**：
  - 「別名で保存」は見積のひも付けを引き継がない（段階2からの動き）。ひも付けを外す・付け替える画面はまだ無い。
  - `MainForm.RefreshCurrent` は、見積詳細に戻ったときに `AnkenDetailForm.RefreshAfterReturn`（見積の読み直し）を呼ぶようになった。ほかの画面から見積詳細へ戻るときも同じ。

### 2026-12-14 Claude：原価見積と案件画面の連携（段階4）

- **Yasuの指示**：EstiCompare移植のあと、案件画面との連携を進める（承認済み）。
- **やったこと**：
  - App：案件画面のタブ「原価見積」（`ProjectCostForm`、`ProjectTab.Cost`）。`ICostScenarioView`（`OpenSaved`・`PresetProject`）を3つの原価見積の画面に実装。`MainForm.OpenCost` が、その種類の画面を案件画面の上に重ね、`CostReturnStrip` で「← 案件画面へ戻る」の帯を付ける。`AppServices.NavigateToCostScenario`・`NavigateToNewCostScenario`。
  - Core：`AnkenDb.ListCostScenariosForProject`（案件に直接＋案件の見積にひも付けたもの。子の案件は含めない）、`CostScenario.CanOpen`。
- **変えていないもの**：DB（版14のまま）、原価見積の画面を左メニューから開いたときの動き。
- **検証（Claude環境）**：Coreテスト667件中654成功・13失敗（テンプレート関連）。既存665件の成否は全件一致、新規2件成功。見積経由のひも付けを外すと新しいテストが失敗することを確かめた。Monoで本体から動かした（MainFormの `DpiChangedAfterParent` はMonoに無いので、試験用のコピーでだけその1行を外した。リポジトリは変えていない）。Windows実機は未確認。
- **次の担当への注意**：
  - このPRはPR #73のブランチから分岐している（#72 → #73 → このPRの順にマージ）。
  - 原価見積の保存データの `anken_id`（見積へのひも付け）は、画面から設定する口がまだ無い。一覧は対応済みなので、見積詳細から作る口を足せば、そのまま案件画面にも出る。
  - 案件画面に新しいタブを足すときは、`ProjectTab` と `TabTitles` と `CreateView` の3か所。新規（未保存）の案件では、概要以外のタブは作られない（`EnsureView`）。

### 2026-12-14 Claude：EstiCompareの移植 第3段階b（複数品番同時比較の画面）

- **Yasuの指示**：EstiCompareは「AIまでは搭載しなくていい」「100％移植」。第3段階aに続けて着手。
- **やったこと**：
  - App：`CostBatchForm`（複数品番の画面）。左メニュー「案件」に1項目。`CostScenarioBar` の名前入力を `CostPrompt` として共用にした（工程名の入力にも使う）。保存一覧のヒントに複数品番の画面名を足した。
  - Core：`CostBatch` に品番の追加（上限10）・取込元からの品番・品番ごとの工程追加・架空利管費率・改定率・実利益率。
- **変えていないもの**：DB（版14のまま）、新旧比較・複数Lotの画面の動き。
- **検証（Claude環境）**：Coreテスト665件中652成功・13失敗（テンプレート関連）。既存662件の成否は全件一致、新規3件成功。上限の判定と送料の差し引きを一時的に壊すと、新しいテストが失敗することを確かめた（送料の方は最初に見逃したため、送料のある入力をテストに足した）。Monoで画面を動かして確かめた（Windows実機は未確認）。
- **次の担当への注意**：
  - このPRはPR #72のブランチから分岐している。#72を先にマージすること。
  - 複数品番の表は1つの `DataGridView`（行＝項目、列＝品番）。行の種類は `RowKind`、工程の行は工程名で品番の工程を引く。編集の確定後に `BeginInvoke` で値を入れ直す（複数Lotと同じ理由）。
  - 外掛け・内掛けの率はEstiCompareの定義（外掛け＝売価に対する率、内掛け＝原価に対する率。`CostCalculator.RateFromCostSell`）。一般的な「マークアップ」と逆に見えるので、テストを書くときは注意。
  - これでEstiCompareの画面（新旧比較・複数Lot・複数品番）は揃った。AIの機能は移植しない。

### 2026-12-14 Claude：EstiCompareの移植 第3段階a（複数Lot見積の画面）

- **Yasuの指示**：EstiCompareは「AIまでは搭載しなくていい」「100％移植」。第2段階のマージ後、第3段階に着手。
- **やったこと**：
  - App：`CostMultiLotForm`（複数Lotの画面）、`CostScenarioBar`（原価見積の画面の上段・保存・開く・未保存の確認。複数品番の画面でも使う）、`CostImportPickerForm`（品番取込の一覧）。左メニュー「案件」に1項目。保存一覧のヒントに、開ける画面の名前を出すようにした。
  - Core：`CostMultiLot` に新規・Lotの追加/複製・品番取込・工程の追加/削除・単価の読み出し・最小ロット比。`CostImport`（保存データから取込元を並べる。自分の種類は出さない）。`CostLotPattern.ProcessRates` のJSONを文字列キー経由にした（形は同じ）。
- **変えていないもの**：DB（版14のまま）、新旧比較の画面、既存の画面の動き。
- **検証（Claude環境）**：Coreテスト662件中649成功・13失敗（テンプレート関連）。既存654件の成否は全件一致、新規8件成功。取込元の除外と工程削除の処理を一時的に壊すと、新しいテストが失敗することを確かめた。Monoで画面を動かして確かめた（Windows実機は未確認）。
- **次の担当への注意**：
  - `CostCompareForm` は上段を自前で持ったまま（`CostScenarioBar` に置き換えていない）。動きは同じなので、置き換えるなら別のPRで。
  - 複数Lotの表は1つの `DataGridView`（行＝工程と集計、列＝Lotごとに3列）。編集の確定後に `BeginInvoke` で値を入れ直す（編集中に表を作り直すと例外になるため）。
  - 複数品番の画面（第3段階b）はClaudeが続けて担当する。取込元は `CostImport.SourcesFor(CostScenarioKinds.Batch, …)` で、旧単価（`OldUnitPrice`）も渡る。

### 2026-12-14 Claude：EstiCompareの移植 第2段階b（新旧比較の画面）

- **Yasuの指示（2026-12-14）**：「その調子で第2段階も進めて」。
- **やったこと**：`CostCompareForm`（新旧比較の画面）、`CostSidePanel`（片側の列）、`CostScenarioLibraryForm`（保存一覧）、`CostEstimatePrinter`（印刷）、`CostUi`（数値の入力・構成バー・利益ゲージ）。左メニュー「案件」に1項目。`MainForm.CanLeaveEmbedded` が新しい `ILeaveConfirm` も確かめるようにした。
- **変えていないもの**：Core、DB、既存の画面の動き。
- **検証（Claude環境）**：Coreテスト654件中641成功・13失敗（テンプレート関連）。第2段階aと成否は全件一致。Monoで画面を動かして確かめた（Windows実機は未確認）。
- **次の担当への注意**：
  - このPRは第2段階a（PR #70）の上に積んである。#70を先にマージする。
  - 原価の計算は画面に書かず、Coreの `CostCalculator`・`CostReconcile`・`CostComparison` を呼ぶ。EstiCompareと結果を揃えるため、丸めを画面側で足さない。
  - 複数Lot・複数品番の画面（第3段階）はClaudeが続けて担当する。保存一覧の `CostScenarioLibraryForm` は種類を引数で受け取る作り。

### 2026-12-14 Claude：EstiCompareの移植 第2段階a（保存とExcel出力）

- **Yasuの指示（2026-12-14）**：「その調子で第2段階も進めて」。
- **やったこと**：DB schema 14（`cost_scenario` 表）、`AnkenDb.ListCostScenarios`・`GetCostScenario`・`AddCostScenario`・`UpdateCostScenario`・`DeleteCostScenario`、`CostScenario`・`CostScenarioData`（EstiCompareの Scenario と同じ項目名のJSON）、`CostEstimateExcel`（4シート）。控え・復元は版11〜14。
- **変えていないもの**：App、既存の表。
- **検証（Claude環境）**：Coreテスト654件中641成功・13失敗（テンプレート関連、mainと同じ）。新規6件成功。既存テストで「現在の版」を確かめる6か所の期待値を13→14に更新（ProjectClosureTests・ProjectHierarchyTests・WorkspaceBackupTests）。
- **次の担当への注意**：
  - 古い版を再現するテストを書くときは、版14で足した `cost_scenario` 表も外す（移行は `IF NOT EXISTS` なので残っていても通る）。
  - 新旧比較の画面（第2段階b）はClaudeが続けて担当する。

### 2026-12-13 Claude：EstiCompare（見積比較）の移植 第1段階（Core）

- **Yasuの指示（2026-12-13）**：EstiCompareの機能を移植する。AIは載せない。AI以外は「100％移植」。客提示用と実態の二本立て・提示原価の逆算・自動補正も含めて移植するのは、Yasuの判断で確定済み。削ったり別の形に変えたりしない。
- **やったこと**：Coreに `CostEstimate`（モデル）・`CostCalculator`（計算）・`CostReconcile`（目標売値への逆算・自動補正・Lot/品番の補正）・`CostComparison`（指標・対照表・転記・逆算・率の連動・交渉メールの定型文）・`CostBatch`／`CostMultiLot`・`CostJson`。対応表は [COST_ESTIMATE.md](COST_ESTIMATE.md)。
- **変えていないもの**：DB（schema 13）、App、既存の `Margin`・`Pricing`・比較表・`quote_breakdown`。
- **検証（Claude環境）**：Coreテスト648件中635成功・13失敗（テンプレート関連、mainと同じ）。新規19件成功、既存629件の成否は全件一致。元のTypeScriptを同じダミー入力で動かした結果（`tests/AnkenDesk.Core.Tests/Fixtures/esticompare-golden.json`）と一致。
- **次の担当への注意**：
  - 数値はdoubleで、丸めはJavaScriptと同じ（`CostCalculator.JsRound`・`Fixed2`）。`Math.Round`（偶数丸め）に置き換えると元と結果がずれ、基準値のテストが落ちる。
  - 既存の `QuantityPattern`（見積の数量条件）と名前が衝突しないよう、移植した型は `Cost` で始めた。
  - 第2段階（保存と新旧比較の画面）はClaudeが続けて担当する。`AnkenDb` の版を上げる可能性がある。

### 2026-12-13 Claude：完了のダイアログに過去の教訓

- **Yasuの指示（2026-12-13）**：「実装をどんどん進めていこう」。DECISIONS.md 14 の再利用の続き（PR #67の次）。
- **やったこと**：`ProjectClosureDialog`の完了のときだけ、右側に参考の一覧と全文の欄。照合はPR #67の`ProjectLessons.Related`。
- **変えていないもの**：DB（schema 13）、Core、記録の欄と完了の処理、再開のダイアログ。
- **検証（Claude環境）**：Coreテスト629件中616成功・13失敗（テンプレート関連、mainと同じ）。Mono上で確認。Windows実機は未確認。
- **次の担当への注意**：ダイアログの照合は、保存済みの得意先・種類で行う（完了は保存していない入力があると始められないため、画面の値と同じになる）。

### 2026-12-13 Claude：案件画面の「過去の教訓」

- **Yasuの指示（2026-12-13）**：「実装をどんどん進めていこう」。DECISIONS.md 14 の残り「結果・理由・教訓の再利用」の第一歩。
- **やったこと**：Core `ProjectLessons.Related`（同じ得意先・同じ種類で照合、一致の強い順）。`SalesProjectsForm`の下段にタブ「過去の教訓（N件）」、「全文を見る」「その案件を開く」。
- **変えたもの**：完了のあとに「完了・再開の履歴」タブを選ぶ処理を、末尾のタブの番号ではなくタブそのもので選ぶようにした（末尾に教訓のタブを足したため）。
- **変えていないもの**：DB（schema 13のまま）、完了のダイアログ、「勝敗・粗利の集計」。
- **検証（Claude環境）**：Coreテスト629件中616成功・13失敗（テンプレート関連、変更前と同じ）。新規2件成功、既存627件の成否は全件一致。Mono上で確認。Windows実機は未確認。
- **次の担当への注意**：
  - 照合は画面の欄の値で行う（保存前の値を含む）。DBの読み直しは`RefreshQuotes`の中（案件を開いた・保存したとき）だけで、欄を変えたときはキャッシュで照合し直す。
  - 下段のタブを番号で選ぶ処理が残っている（`AddChild`の`SelectedIndex = 2`）。タブの順を変えるときは注意。

### 2026-12-13 Claude：ホームに固定した案件と、未分類の資料の件数

- **Yasuの指示（2026-12-13）**：「実装をどんどん進めていこう」。DECISIONS.md 28（ホームのダッシュボード）のうち、固定案件と未分類。
- **やったこと**：Coreに`AnkenDb.ListPinnedProjects`・`IsProjectPinned`・`SetProjectPinned`（上限8件）、`LocalDocumentStore.OpenExisting`・`CountUnassigned`。Appの`SalesProjectsForm`に「☆ ホームに固定／★ ホームの固定を外す」、`MainForm`に「★ 固定した案件」の帯と、資料ボタンの未分類の件数。
- **変えていないもの**：DBの版（schema 13のまま。固定は`settings`表のキー`home:pinned_projects`）、資料の保管庫の形式、左メニュー。
- **検証（Claude環境）**：Coreテスト627件中614成功・13失敗（テンプレート関連、変更前と同じ）。新規4件成功、既存623件の成否は全件一致。Mono上で固定ボタンを確認。ホームの帯は未確認。Windows実機は未確認。
- **次の担当への注意**：
  - `MainForm`の本体は7行になった（見出し・タイル・案件の期限の帯・固定した案件の帯・タブ・一覧・下段のボタン）。帯の行は該当が無いと高さ0。
  - `Reload(bool dashboard = true)`：検索欄の入力では`false`で呼び、固定と未分類の件数を読み直さない（保管庫の読み取りを打鍵ごとにしないため）。
  - 固定の上限8件は仕様に無い、Claudeの判断。変えるなら`AnkenDb.MaxPinnedProjects`とHOME_DASHBOARD.md。
  - DECISIONS 28の残り（新着・ToDo・カスタマイズ）は未着手。ToDoは正本が既存のToDoアプリなので、何を出すかYasuに確認してから。

### 2026-12-13 Claude：営業案件の結果の集計と、理由・教訓の一覧

- **Yasuの指示（2026-12-13）**：「実装をどんどん進めていこう」。PR #64の記録を使う次の段階。
- **やったこと**：`ResultStatsForm`（左メニュー「勝敗・粗利の集計」）にタブ3つ（営業案件の結果（得意先別）・（種類別）・理由・教訓）。Coreに`ProjectOutcomeStats.Compute`と`AnkenDb.ListAllProjectEvents`。
- **変えていないもの**：DB（schema 13のまま）、品番の見積の勝敗・粗利の4タブと集計、左メニュー。
- **検証（Claude環境）**：Coreテスト623件中610成功・13失敗（テンプレート関連、変更前と同じ）。新規1件成功、既存622件の成否は全件一致。Mono上で確認。Windows実機は未確認。
- **次の担当への注意**：
  - 成立率の分母は成立＋不成立だけ。見送り・中止・その他・記録なしを入れると、品番の見積の受注率と意味がずれる。
  - 期間は完了日で絞る。schema 13より前の完了は日付が無いので、期間を指定すると数えない。

### 2026-12-13 Claude：営業案件の完了・再開と、結果・理由・教訓（schema 13）

- **Yasuの指示（2026-12-13）**：「実機での確認は先送りで、とりあえず実装をどんどん進めていこう」。結果の選び方は、Yasuの選択で「固定の選択肢＋自由記述」。
- **やったこと**：Coreに`CloseSalesProject`・`ReopenSalesProject`・`ListProjectEvents`、`ProjectOutcomes`（成立／不成立／見送り・中止／その他）、表`sales_project_event`（schema 13）。`UpdateSalesProject`で完了を切り替えたときも、結果の記録なしとして履歴に残す。Appに`ProjectClosureDialog`、`SalesProjectsForm`の「状態」の行・「完了にする…／再開する…」・タブ「完了・再開の履歴」。
- **変えたもの**：`SalesProjectsForm`の「完了」のチェックを外した（ダイアログに一本化）。保存は完了の状態を変えない。
- **検証（Claude環境）**：Coreテスト621件中608成功・13失敗（テンプレート関連、変更前と同じ）。新規4件成功、既存617件の成否は全件一致。既存テスト4か所の期待値をschema 12→13に直した。Mono上で確認。Windows実機は未確認。
- **次の担当への注意**：
  - 古い版のDBを再現するテストで表を外すときは、`sales_project_event`も外す。移行は`CREATE TABLE IF NOT EXISTS`なので、外し忘れても移行自体は通る。
  - PR #63（ホームの案件の期限、マージ済み）は、完了した案件を出さない。このPRで完了した案件も、ホームの知らせから外れる。
- **mainを取り込んだ後（PR #63のマージ後）**：文書3つの先頭の追記の衝突を、両方の記録を残して直した。ビルド成功。Coreテスト622件中609成功・13失敗（テンプレート関連）。main（618件）の成否は全件一致、このPRの新規4件も成功。

### 2026-12-13 Claude：ホームに期限が近い営業案件を出す

- **Yasuの指示（2026-12-13）**：「実機での確認は先送りで、とりあえず実装をどんどん進めていこう。実機を触っておかしい所を個別で直していけばいい」。以後、Windows実機の確認を待たずに実装を続ける（確認前に「動いた」と書かない規則は変わらない）。
- **やったこと**：ホーム（`MainForm`）の集計タイルの下に、期限を過ぎた・3日以内に期限が来る営業案件の知らせの帯と「期限の近い案件を見る」ボタン。一覧`ProjectDeadlinesForm`から案件画面を開く。集計はCore `ProjectDeadlines.List`。
- **変えていないもの**：DB・保存形式（schema 12）、品番の回答期限のタイル・タブ・一覧。
- **検証（Claude環境）**：Coreテスト618件中605成功・13失敗（テンプレート関連、変更前と同じ）。新規1件成功、既存617件の成否は全件一致。ホームの帯はMonoで未確認。Windows実機は未確認。
- **次の担当への注意**：
  - `MainForm`の本体の行は6行になった（見出し・タイル・案件の期限の帯・タブ・一覧・下段のボタン）。帯の行は該当が無いと高さ0。
  - 未マージのPR #58も`MainForm`の下段のボタン（`BuildHomeActions`）を変えている。このPRは`BuildMain`の行の定義と`Reload`に触れている。

### 2026-12-11 Claude：得意先・案件・品番の階層 第4段階（案件一覧・ホーム・進捗）

- **Yasuの指示（2026-12-11）**：「マージした、第4段階も進めて」。承認済みの設計（PROJECT_HIERARCHY.md）の最後の段階。
- **やったこと**：
  - 案件一覧（`AnkenListView`）に列「得意先（会社）」「営業案件」と、得意先（会社）の絞り込み。
  - ホーム（`MainForm`）の案件の欄に「営業案件：親 ＞ 子」の行。
  - 案件一覧とホームの検索で、得意先（会社）と営業案件の名前も見る。
  - 進捗・催促（`ProjectProgressForm`）の案件の欄を木の順にし、集計の下に得意先・親の案件・中の案件の数。
  - Coreに`ProjectPaths.PathOf`（親からたどった名前）と、`Home.Filter`／`Home.Matches`の追加の検索項目を受ける版。Appに`HierarchyLabels`（見積→会社名・営業案件名の対応表）。
- **変えていないもの**：DB・保存形式（schema 12）、Excelの書き出しの列、ホームの列と幅、催促の対象（中の案件の品番は親に合算しない）、`Home.Filter`の従来の版。
- **検証（Claude環境）**：Coreテスト617件中604成功・13失敗（テンプレート関連、変更前と同じ）。新規2件成功、既存615件の成否は全件一致。ビルド警告は既存5件（第3段階で増えた`ProjectKindsForm.Move`の警告は改名で消した）。Mono上で案件一覧と進捗画面を確認。ホームはMonoで起動できず未確認。Windows実機は未確認。
- **次の担当への注意**：
  - 品番（見積）の行に会社名・営業案件名を出すときは、`HierarchyLabels.Load(db)`を画面の読み直しごとに作る。見積1件ごとにDBを引かない。
  - ホームの`MainForm`は、未マージのPR #58（左メニューの整理）も変更している。このPRで触ったのは、一覧の読み直し・検索・書き出しと検索欄の見出しだけで、#58の変更箇所とは重ならない。
  - 得意先・案件・品番の階層の4段階は、これで全部実装した。会社PCでの移行と表示の確認が済むまで、この流れの画面に大きく手を入れないでほしい。

### 2026-12-11 Claude：得意先・案件・品番の階層 第3段階（案件画面）

- **Yasuの指示（2026-12-11）**：「どんどん進めて」。承認済みの設計（PROJECT_HIERARCHY.md）の第3段階。
- **やったこと**：案件画面（`ProjectHubForm`）の上の欄に得意先の絞り込みと木の並び（`ProjectTree`）。「概要・品番」（`SalesProjectsForm`）に得意先・親の案件・期限・「種類の登録…」（`ProjectKindsForm`）、下の段のタブ「見積のある品番」「品番だけ（見積なし）」「この案件の中の案件」（`ChildProjectDialog`）。Coreに得意先・期限も含めて1回で保存する`UpdateSalesProject`の版と`ListChildProjects`。DB・保存形式は不変（schema 12）。
- **変えていないもの**：既存の見積の関連付け・品番の登録・解除・読み直し、資料・記憶などへのボタン、タブの並び。左メニュー。
- **検証（Claude環境）**：Coreテスト613件中600成功・13失敗（テンプレート関連、変更前と同じ）。新規1件成功、既存612件の成否は全件一致。Mono上で表示と操作を確認。Windows実機は未確認。
- **次の担当への注意**：
  - `SalesProjectsForm`の`OpenProjectRequested`は、案件画面が受けて案件を切り替える。受け手が無い単独の画面では、その画面で開く。
  - 案件の並びは`ProjectTree.Order`を使う（得意先→案件→中の案件、進行中を先、名前順）。案件を並べる画面を足すときは、これにそろえる。
  - 第4段階（案件一覧・進捗・ホームに得意先と親子を出す）もClaudeが続けて担当する予定。
  - PR #60（得意先の管理画面）のマージ後に、mainを取り込んで文書の衝突を直した。取り込んだ後の検証は、下の「mainを取り込んだ後」のとおり。
- **Codexのレビュー対応**：指摘4件（上の欄の幅、期限のチェック、未追加の品番入力、種類の名前変更）をすべて直した。内容はPROJECT_HIERARCHY.md「第3段階の実装」。直した後も、Coreテスト615件中602成功・13失敗（テンプレート関連）で、成否は直す前と全件一致。
- **mainを取り込んだ後（PR #60のマージ後）**：ビルド成功・既存警告5件。Coreテスト615件中602成功・13失敗（テンプレート関連）。PR #60の時点の614件の成否は全件一致、このPRの新規1件も成功。

### 2026-12-11 Claude：得意先・案件・品番の階層 第2段階（得意先の管理画面）

- **Yasuの指示（2026-12-11）**：「どんどん進めて」。承認済みの設計（PROJECT_HIERARCHY.md）の第2段階。
- **やったこと**：`ClientsForm`を得意先（会社）を軸にした画面に作り替えた（会社の追加・名前の変更・削除・まとめ、得意先・種別の付け替え、得意先が未設定の案件への設定）。従来の得意先・種別の追加・名前の変更・削除はそのまま。Coreに`AddClient(name, customerId)`と`MergeCustomer(from, into, now)`。DB・保存形式は不変（schema 12）。
- **変えていないもの**：左メニューの表示名「得意先・種別」（PR #58の`MainForm`と衝突させないため。改名はPR #58のマージ後に別に提案する）。`RegisterForm`からこの画面をダイアログで開く動きもそのまま。
- **検証（Claude環境）**：Coreテスト614件中601成功・13失敗（テンプレート関連、変更前と同じ）。新規2件成功、既存612件の成否は全件一致。Mono上で表示と操作を確認。Windows実機は未確認。
- **次の担当への注意**：
  - 得意先・種別を作るときに会社を決めたいときは`AddClient(name, customerId)`を使う。`AddClient(name)`は名前の全角空白より前から会社を決める（無ければ作る）。
  - 会社をまとめると、元の会社の案件の版（revision）が上がる。開いている案件画面で古い版のまま保存すると拒否されるので、読み直してから保存する。
  - 次の第3段階（案件画面の木・子の案件・期限・種類・品番だけ）もClaudeが続けて担当する。`SalesProjectsForm`と`ProjectHubForm`には大きく手を入れないでほしい。

### 2026-12-11 Claude：得意先・案件・品番の階層 第1段階（DBとCore、PR #58とは別のPR）

- **Yasuの承認（2026-12-11）**：[PROJECT_HIERARCHY.md](PROJECT_HIERARCHY.md)の設計で進める。一番上は得意先（会社）、得意先ごとに案件、案件の中に子の案件。品番はどの案件にも置ける。種類は登録制。
- **やったこと**：DB schema 12と移行。`customer`新設、`client.customer_id`、`sales_project`に`parent_id`・`customer_id`・`due_date`、`project_kind`、`project_part`。`AnkenDb`に得意先・種類・品番だけ・親子・移動・期限のAPI。`LinkQuoteToProject`は、得意先の決まった案件へ違う得意先の見積を拒否する。`WorkspaceBackup`はschema 11・12を受け付ける。`SalesProjectsForm`の種別の候補をDBの一覧に。
- **検証（Claude環境）**：Coreテスト612件中599成功・13失敗（テンプレート関連、変更前と同じ）。新規16件、既存596件の成否は全件一致。主要な決まり4つの変異で、テストが失敗することを確認。Monoで起動と案件画面を確認。**Windows・実データの移行は未確認。**
- **次の担当への注意**：
  - schema 12になった。古い版のDBを再現するテストでは、schema 12の表・列も外す必要がある（`MailTrackingTests.V12TablesRemoved`、`ProjectHierarchyTests.BackToV11`が例）。`sales_project`の新しい列は外部キー付きなので、表を作り直して外す。
  - `ReadProject`は15列を読む。別の列を後ろに続ける問い合わせでは、先頭9列だけを読む`ReadProjectBase`を使う（`AnkenDb.Progress.cs`）。
  - 次の段階（得意先の画面、案件画面の木・子の案件・期限・種類・品番だけ、一覧の表示）もClaudeが担当する予定。それまで`SalesProjectsForm`・`ProjectHubForm`・`ClientsForm`と`AnkenDb.Projects.cs`・`AnkenDb.Customers.cs`を大きく変えないでほしい。

### 2026-12-11 Claude：重複した入口の整理（第3段階、PR #58に追加）

- **Yasuの承認（2026-12-11）**：メールの表示名3つの変更と、ホーム下段の重複ボタン2つの削除。
- **やったこと**：左メニュー「受信メールから取り込む」→「見積書メールを品番へ取り込む」、「受信メールの自動仕分け」→「受信メールを品番へ仕分け」（`TriageForm`の見出し・確認文も）。案件画面のタブ「メール」→「メール（会話の保全）」。ホーム下段から「既存ToDoとの連携」「AI相談（手動連携）」を外し、残る2つのドロップ先を50%ずつに。使われなくなった`_navManualAi`を削除。左メニューの幅を250→290px（長い名前が切れるため）。
- **変えていないもの**：催促・AI相談の入口（対象・渡す内容が違う）。見積詳細のメニュー「受信メールから取り込む」。機能・DB・Core。
- **検証（Claude環境）**：ビルド成功・既存警告5件。Coreテスト596件中583成功・13失敗（テンプレート関連、変更前と同じ）。Mono＋Xvfbで左メニューの名前・ホーム下段・案件画面のタブ名を確認。**Windows未確認。**
- **次の担当への注意**：メール機能は3つあり、取り込み先が違う（品番の案件／品番の案件／営業案件）。新しいメール機能を足すときは、どれとも違うことが分かる名前にする。調査表は[PROJECT_HUB.md](PROJECT_HUB.md)。

### 2026-12-11 Claude：左メニューの並び替えと改名（第2段階の完了、PR #58に追加）

- **Yasuの承認（2026-12-11）**：毎日使う項目を上に集める並び。区分は「案件／資料／メール／ToDo・AI／集計・出力／登録・管理／設定」。「営業案件（親）」→「営業案件」に改名。「資料の分類ルール」は「登録・管理」へ。項目の追加・削除なし。
- **やったこと**：`MainForm`の左メニュー（`items`）の並びと区分見出し、表示名1つ。`ProjectProgressForm`の案内文の「営業案件（親）」を「左メニュー『営業案件』」へ。`SalesProjectsForm`の`Text`・Coreのクラス・DB・画面内の「親案件」という用語は変えていない。並びの表は[PROJECT_HUB.md](PROJECT_HUB.md)。
- **検証（Claude環境）**：ビルド成功・既存警告5件。Coreテスト596件中583成功・13失敗（テンプレート関連、変更前と同じ）。Mono＋Xvfbでメニューの順番と案件画面の動作を確認。**Windows未確認。**
- **次の担当への注意**：左メニューに項目を足すときは、上表の区分のどこに入るかをYasuに確認する。第3段階（重複した入口：催促・AI相談・メール取込）は未着手。

### 2026-12-11 Claude：左メニューから案件ごとの5項目を外した（第2段階の一部）

- **Yasuの承認（2026-12-11）**：案件画面のタブに入った5項目を左メニューから外す。外したのは「営業案件の進捗・催促」「案件別の相談準備」「案件の相談履歴」「案件記憶・判断履歴」「営業案件のメール追跡」。「既存ToDoとの連携」は残す。
- **やったこと**：`MainForm`の左メニュー（`items`）から5行を削除。資料画面の案内文の「営業案件のメール追跡」を「案件画面の『メール』タブ」に。各仕様書の開き方の記述を更新。
- **検証（Claude環境）**：ビルド成功・既存警告5件。Coreテスト596件中583成功・13失敗（テンプレート関連、変更前と同じ）。Mono＋Xvfbで5項目がメニューに無いこと、案件画面と案件IDなしの進捗画面が動くことを確認。**Windows未確認。**
- **次の担当への注意**：外した画面のクラスは残っている。案件IDなしの`Open*`は単独画面を開くので、削除しないこと。全案件のメール追跡の一覧は今どこからも見えない（Yasu承知）。必要になったら、メール区分に一覧を戻す。
- 第2段階の残り（区分の並び・表示名・「資料の分類ルール」の置き場所）は、Yasuの確認待ち。Claudeが続けて担当する予定。

### 2026-12-11 Claude：案件を中心にした画面への組み替え（PR #57、第1段階）

- **Yasuの決定（2026-12-11）**：UIは色ではなく配置・導線が悪い。案件を中心にした画面へ組み替える。**`docs/ui-mock/claude/CHATGPT_PROMPT.md`の「左メニューは既存の6区分・約28項目のまま」という制約は外す。** 機能は消さず、置き場所を変える。`docs/ui-mock/claude/IMPLEMENTATION_ORDER.md`の「左メニューの構成を維持」も同じく外れた。
- 進め方：(a) 案件画面 → (b) 左メニューをDECISIONS.md「UI・実務フロー」の区分に沿って整理 → (c) 重複した入口（催促・AI相談・メール取込）を片付ける。PRは段階ごとに分ける。
- **やったこと（(a)）**：新規`ProjectHubForm`（8タブ）。既存の案件別画面7つと`SalesProjectsForm`に`IProjectScopedView`（案件の固定・離脱確認・読み直し）を実装。`MailTrackingForm`・`LocalDocumentsForm`に案件で絞る表示を追加。`MainForm`の`OpenTodo/OpenMemory/OpenProgress/OpenDocuments/OpenConsultation/OpenConsultationHistory`は、案件IDがあれば案件画面のタブを開く。左メニュー切り替え時の未保存確認`CanLeaveEmbedded`を追加。詳細は[PROJECT_HUB.md](PROJECT_HUB.md)。
- **検証（Claude環境）**：ビルド成功・既存警告5件。Coreテスト596件中583成功・13失敗（テンプレート関連、変更前と同じ）。Mono＋Xvfbで実際のexeを操作し、8タブ・切り替え・新規・単独画面→案件画面→戻るを確認。**Windows未確認。**
- **未検証**：Windowsでの表示、未保存確認のMessageBox、見積詳細→案件画面への戻り、125%表示。
- **次の担当への注意**：
  - 案件ごとの画面を新しく作るときは、`IProjectScopedView`を実装し、`ProjectHubForm`の`ProjectTab`と`CreateView`に足す。単独でも開けるよう、案件IDは省略可能な引数にする。
  - `MainForm`の`Open*`は案件IDがあると案件画面へ行く。単独画面を開きたい場合は案件IDなしで呼ぶ。
  - 第2段階（左メニュー整理）もClaudeが続けて担当する予定。それまで`MainForm.cs`の左メニュー（`items`）とナビ関連は大きく変えないでほしい。
  - 既知の既存課題（今回は変えていない）：`ProjectProgressForm.Reload`は、行が0件なのに`FirstDisplayedScrollingRowIndex`が0を返す環境（Mono）で範囲外になる。Windowsでは-1が返るため問題にならない見込み（推論）。

### 2026-12-11 Claude：PDFの本文検索（PR #56）

- やったこと：資料保管庫の「ローカル本文検索」で、PDFの中の文字を探せるようにした。日本語（ToUnicode、Shift-JIS/UCS-2/EUC系CMap）、欧文、PDF 1.5以降の圧縮構造、追記更新、フォームXObject、Flate/LZW/ASCII85/ASCIIHex/RunLength。康煕部首・CJK互換漢字は通常の漢字に直す。暗号化PDF・中身がPDFでないもの・文字を持たないPDF（スキャン）は「本文対象外」に数える。
- 変更したファイル：`src/AnkenDesk.Core/PdfTextExtractor.cs`（新規）、`src/AnkenDesk.Core/LocalDocumentStore.Search.cs`、`tests/AnkenDesk.Core.Tests/PdfTextExtractorTests.cs`（新規）、OFFICE_TEXT_SEARCH.md、MAIL_TRACKING.md、STATUS.md、GAP_ANALYSIS.md、README.md、本書。画面・DB・保存形式・パッケージは変えていない。
- 検証（Claude環境、テンプレート無しの診断用コピー）：変更前 main `db446ba` 571件中558成功・13失敗 → 変更後596件中583成功・13失敗（同じテンプレート関連）。既存571件の成否は全件一致、追加25件すべて成功。ビルド成功（Appのnet48を含む）、警告は既存5件のみ。テストの一部は、わざと実装を壊して失敗することを確かめた。テスト外で、LibreOffice・cairo・reportlab製のダミー日本語PDF、オブジェクトストリーム形式、暗号化、各符号化をpdftotextと照合し、壊したPDF 6,000件で想定外の例外が無いことを確かめた（詳細はOFFICE_TEXT_SEARCH.md）。ChatGPT環境（テンプレートあり）では596件すべて成功するはず（推論、未確認）。
- 未検証：Windows（.NET Framework 4.8）での実行。Word・Excel・Acrobat・複合機・CADなど、実際の業務で使う出力元のPDFでの抽出。画面での件数の見え方。PDFの多い保管庫での検索速度。
- 次の担当への注意：
  - 内容ストリームの改行は「文字を置く高さが変わったとき」だけ入れる。ETごとに改行すると、同じ行の語が分かれて検索に当たらなくなる。`cm`とq/Qの高さも足している。
  - 字句の合計・展開量・ページ・フォームの入れ子の上限は、互いを呼び合うフォームや圧縮爆弾への対策なので外さない。
  - 抽出中の想定外の例外（FormatExceptionなど）は`InvalidDataException`に変えて、そのファイルだけエラーにしている。検索全体を止めないため。
  - ストリームの中身に現れた「n 0 obj」は、オブジェクトとして拾わない（ストリームを飛ばして走査する）。
  - 文字を持たないPDFを「本文対象外」に数える判定は`LocalDocumentStore.Search.cs`側にある（抽出結果が空白だけか）。
  - 残した課題：印刷・コピー制限だけの暗号化PDF（閲覧パスワードが空）の復号、検索のたびの再抽出をやめるための抽出結果の保存、Type3フォント・`/Differences`による欧文の文字の置き換え、縦書きの順序、OCR（対象外の方針）。

### 2026-12-11 Claude：共同開発の約束（PR #53）、Office文書の本文検索（PR #54）、Shift-JISテキストの本文検索（PR #55）

- やったこと：本書を作り、AGENTS.md・CLAUDE.mdから参照した。資料保管庫の「ローカル本文検索」で、Word・Excel・PowerPoint（docx/docm/xlsx/xlsm/pptx/pptm）とShift-JISのテキストの本文を探せるようにした。
- 変更したファイル：`src/AnkenDesk.Core/OfficeTextExtractor.cs`（新規）、`src/AnkenDesk.Core/LocalDocumentStore.Search.cs`、`tests/AnkenDesk.Core.Tests/OfficeTextExtractorTests.cs`（新規）、`OFFICE_TEXT_SEARCH.md`（新規）、`src/AnkenDesk.Core/TextFileDecoder.cs`（新規）、`tests/AnkenDesk.Core.Tests/TextFileDecoderTests.cs`（新規）、`src/AnkenDesk.Core/AnkenDesk.Core.csproj`、MAIL_TRACKING.md、STATUS.md、GAP_ANALYSIS.md、HANDOFF.md §8-15、README.md。画面・DB・保存形式は変えていない。**パッケージ`System.Text.Encoding.CodePages` 8.0.0を追加（Yasu承認）。** 配布物にDLLが1つ増え、exe.configの`System.Runtime.CompilerServices.Unsafe`の読み替えが6.0.0.0になる。
- 検証（Claude環境、テンプレート無しの診断用コピー）：変更前542件中529成功・13失敗、Office検索後564件中551成功、Shift-JIS追加後571件中558成功・13失敗（同じテンプレート関連）。各段階で既存の成否は全件一致、追加29件すべて成功。ビルド成功、警告は既存5件のみ。ChatGPT環境（テンプレートあり）では571件すべて成功するはず（推論、未確認）。
- 未検証：Windows（.NET Framework 4.8）での実行（パッケージ追加後の起動を含む）、実際の業務文書での速度、画面での件数・エラーの見え方。
- 次の担当への注意：
  - `SearchText`の件数の意味は変えていない。パスワード付きのOffice文書は「本文対象外」に、20MiB超・展開上限・文字数上限は「上限」に数える。
  - 抽出はXMLのDTDを禁止し、展開量・文字数に上限を設けている。上限を外したり、`ReadElementContentAsString`で読んだりしない（直後の要素を読み飛ばす不具合になる）。
  - 文字コードの判別順（BOM→UTF-8→Shift-JIS）を変えない。UTF-8として正しいものをShift-JISとして読むと文字化けする。
  - 配布するときは、publishフォルダの中身を一式入れ替える（DLLとexe.configが増減するため）。
  - 残した課題：PDFの本文、旧Office形式、EUC-JP・emlのMIME解読、抽出結果の保存による高速化。

### 2026-12-10以前 ChatGPT（記録の要約、Claudeが作成）

- PR #48〜#52で、ホーム・案件一覧・横断検索・ファイル管理の画面調整と、単独品番と親案件を選んで登録する機能を追加した。各PRの本文に、寸法の根拠とWindows確認項目がある。
- それ以前の機能の経緯は[DEVLOG.md](DEVLOG.md)、[ROADMAP.md](ROADMAP.md)、[GAP_ANALYSIS.md](GAP_ANALYSIS.md)、機能別の仕様書にある。
- 画面の改修順は[docs/ui-mock/claude/IMPLEMENTATION_ORDER.md](docs/ui-mock/claude/IMPLEMENTATION_ORDER.md)。
