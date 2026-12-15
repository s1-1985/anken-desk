# anken-desk

**共同開発:** ClaudeとChatGPTが並行して開発している。手順と引き継ぎは[COLLABORATION.md](COLLABORATION.md)。
**最新:** フォルダの点検（Explorerで動かした・足したファイルを前回と比べて出し、直下のファイルは確認のうえ移す）。[FOLDER_AUDIT.md](FOLDER_AUDIT.md)
**最新:** 案件画面に「確認事項」タブ（相手に確かめること・回答・状態）を追加し、期限を過ぎた未回答をホームに出すようにした（DB schema 19）。[PROJECT_QUESTIONS.md](PROJECT_QUESTIONS.md)
**最新:** 相談準備で共通知識を選んで相談文に入れられるようにした（最大5件、選んだときだけ）。[KNOWLEDGE_LIBRARY.md](KNOWLEDGE_LIBRARY.md)
**最新:** 共通知識ライブラリ（登録・版・有効期限・検索。DB schema 18）。[KNOWLEDGE_LIBRARY.md](KNOWLEDGE_LIBRARY.md)
**最新:** メール追跡の画面から、追跡中の会話への返信・全員に返信の下書きをOutlookで開けるようにした（送信はOutlookで本人がする）。[MAIL_REPLY.md](MAIL_REPLY.md)
**最新:** 横断検索で、全案件の記憶・判断も探せるようにした（DECISIONS 07の最初の段階）。[MEMORY_SEARCH.md](MEMORY_SEARCH.md)
**最新:** AI相談（手動連携）で、案件を決めずに相談を保存し、後から案件に紐付けられるようにした（DECISIONS 22の一部）。[FREE_CONSULTATION.md](FREE_CONSULTATION.md)
**最新:** 資料の保管庫で、コピーの途中で止まった取り込みを次回やり直せるようにし、ほかの処理が使用中なら最大15秒待つようにした（PR #82のレビュー指摘）。
**最新:** メール追跡に「起動時の追補」を追加（設定でON、初期OFF。起動中のOutlookだけ使う）。[MAIL_STARTUP_CATCHUP.md](MAIL_STARTUP_CATCHUP.md)

**最新:** メール追跡で、登録した会話とは別の会話を、件名・品番から候補に出し、承認したものだけ追跡に加えるようにした。DBの版が17に上がる。Windows・Outlook実機は未確認。[MAIL_THREAD_CANDIDATES.md](MAIL_THREAD_CANDIDATES.md)参照。

**最新:** 営業案件のフォルダを、確認のあとでWork spaceの `_営業案件＼会社＼案件` に作れるようにした。中に作るフォルダは、案件の種類ごとの雛形で決める。DBの版が16に上がる。Windows実機は未確認。[PROJECT_FOLDERS.md](PROJECT_FOLDERS.md)参照。

**最新:** 案件画面に「戦略・方針」「制約・前提」の欄と「方針の変更履歴」タブを追加した。戦略・制約を書き換えると理由を尋ね、変更前・変更後と一緒に残す。DBの版が15に上がる。Windows実機は未確認。[PROJECT_POLICY.md](PROJECT_POLICY.md)参照。

**最新:** 原価見積の保存欄に「見積」の行を追加した（ひも付けた見積の表示・選び直し・外す。別名で保存でも引き継ぐ）。Windows実機は未確認。[COST_ESTIMATE.md](COST_ESTIMATE.md)参照。

**最新:** 見積詳細に「原価見積」タブを追加した。品番・品名を入れて新旧比較・複数Lot・複数品番を作り、その見積にひも付ける。Windows実機は未確認。[COST_ESTIMATE.md](COST_ESTIMATE.md)参照。

**最新:** 案件画面に「原価見積」タブを追加した。営業案件にひも付けた新旧比較・複数Lot・複数品番を、そこから開く・新しく作る。Windows実機は未確認。[COST_ESTIMATE.md](COST_ESTIMATE.md)参照。

**最新:** 左メニュー「複数品番同時比較（一斉改定）」を追加した。EstiCompareの複数品番の画面を移植（取込・揃える・一発整合・保存つき）。Windows実機は未確認。[COST_ESTIMATE.md](COST_ESTIMATE.md)参照。

**最新:** 左メニュー「複数Lot見積（数量別の単価）」を追加した。EstiCompareの複数Lot見積を、AIの相場照合を除いて移植（品番取込・一発整合・保存つき）。Windows実機は未確認。[COST_ESTIMATE.md](COST_ESTIMATE.md)参照。

**最新:** 左メニュー「見積の新旧比較（原価内訳）」を追加した。EstiCompareの新旧見開きの画面を、AIを除いて移植（保存・一覧・Excel・印刷つき）。Windows実機は未確認。[COST_ESTIMATE.md](COST_ESTIMATE.md)参照。

**最新:** EstiCompareから移植した原価内訳を、業務DBに保存できるようにした（DBの版14）。Excel出力も移植。画面は次の段階。[COST_ESTIMATE.md](COST_ESTIMATE.md)参照。

**最新:** 以前のアプリEstiCompare（見積比較）の計算を、AIを除いてCoreへ移植した（第1段階。画面は次の段階）。[COST_ESTIMATE.md](COST_ESTIMATE.md)参照。

**最新:** 完了のダイアログに、同じ得意先・種類の過去の教訓を参考として出すようにした。Windows実機は未確認。[PROJECT_CLOSURE.md](PROJECT_CLOSURE.md)参照。

**最新:** 案件画面に、同じ得意先・種類の過去の理由・教訓を並べるタブ「過去の教訓」を足した。Windows実機は未確認。[PROJECT_CLOSURE.md](PROJECT_CLOSURE.md)参照。

**最新:** ホームに、固定した営業案件の帯と、未分類の資料の件数を出すようにした。Windows実機は未確認。[HOME_DASHBOARD.md](HOME_DASHBOARD.md)参照。

**最新:** 「勝敗・粗利の集計」に、営業案件の結果（得意先別・種類別）と理由・教訓の一覧を足した。Windows実機は未確認。[PROJECT_CLOSURE.md](PROJECT_CLOSURE.md)参照。

**最新:** 営業案件の完了で、結果・理由・教訓を記録し、完了・再開の履歴を残すようにした（DB schema 13）。Windows実機は未確認。[PROJECT_CLOSURE.md](PROJECT_CLOSURE.md)参照。

**最新:** ホームに、期限を過ぎた・3日以内に期限が来る営業案件の件数を出し、一覧から案件画面を開けるようにした。Windows実機は未確認。[PROJECT_HIERARCHY.md](PROJECT_HIERARCHY.md)参照。

**最新:** 案件一覧に「得意先（会社）」「営業案件」の列と会社の絞り込み、ホームの案件の欄に営業案件の名前、進捗画面に得意先→案件→中の案件の並びを足した。Windows実機は未確認。[PROJECT_HIERARCHY.md](PROJECT_HIERARCHY.md)参照。

**最新:** 案件画面で、得意先の絞り込み、得意先→案件→中の案件の並び、期限、種類の登録、見積の無い品番、中の案件の追加ができるようにした。Windows実機は未確認。[PROJECT_HIERARCHY.md](PROJECT_HIERARCHY.md)参照。

**最新:** 「得意先・種別」の画面を、得意先（会社）を軸にした画面にした。会社名の直し・会社のまとめ・得意先・種別の付け替え・得意先が未設定の案件の設定ができる。Windows実機は未確認。[PROJECT_HIERARCHY.md](PROJECT_HIERARCHY.md)参照。

**最新:** [得意先・案件・品番の階層](PROJECT_HIERARCHY.md)のDBとCoreを実装（schema 12）。一番上を得意先（会社）にし、案件が子の案件を持てる。既存データは起動時に控えを作ってから移行する。画面は次の段階。Windows実機・実データの移行は未確認。

**最新:** メール機能の表示名を、中身が分かる名前に変えた（見積書メールを品番へ取り込む／受信メールを品番へ仕分け／メール（会話の保全））。ホーム下段の重複ボタン2つを外した。[PROJECT_HUB.md](PROJECT_HUB.md)参照。

**最新:** 左メニューを毎日使う順に並べ替え、「営業案件（親）」を「営業案件」に改名した。項目の追加・削除なし。[PROJECT_HUB.md](PROJECT_HUB.md)参照。

**最新:** 左メニューから、案件画面のタブに入った5項目（進捗・相談準備・相談履歴・記憶・メール追跡）を外した。機能は案件画面に残る。[PROJECT_HUB.md](PROJECT_HUB.md)参照。

**最新:** [案件画面](PROJECT_HUB.md)を追加。「営業案件（親）」で案件を1つ選ぶと、概要・進捗・メール・資料・記憶・相談・ToDoをタブで切り替えられる。案件ごとの各ボタンは案件画面のタブを開く。Core・DBは不変。Windows実機は未確認。[STATUS.md](STATUS.md)参照。

**最新:** [PDFの本文検索](OFFICE_TEXT_SEARCH.md)を追加。資料保管庫のPDF（文字を持つもの、日本語を含む）の本文を、外部ライブラリなしにローカルで検索できる。暗号化・スキャン画像だけのPDFはファイル名のみ。新規25件成功、Windows実機は未確認。

**最新:** [Office文書の本文検索](OFFICE_TEXT_SEARCH.md)を追加。資料保管庫のWord・Excel・PowerPoint（2007以降の形式）とShift-JISのテキストの本文を、ローカルで検索できる。旧形式は従来どおりファイル名のみ。新規29件成功、Windows実機は未確認。

**最新:** [保存済み記憶の根拠資料一覧](MEMORY_DOCUMENT_EVIDENCE.md)を追加。過去の受領根拠と現在の分類/関連を分け、再検証して保管庫内の保存場所へ戻れる。新規12件成功、Windows/Explorer実機は未確認。

**最新:** [記憶から元相談・判断への参照](MEMORY_EVIDENCE_NAVIGATION.md)を追加。当時と最新の判断を分けて確認し、元の相談全文へ戻れる。main統合済みを基点に開発。新規13件成功、Windows実機は未確認。

**最新:** [採用判断から記憶下書き](DECISION_MEMORY_DRAFTS.md)を追加。選択した採用範囲と理由を、本人が編集/確認して暫定の判断記憶へ登録できる。出典を構造化保持し、判断更新・二重登録・改変を検出。新規16件成功、Windows実機は未確認。

**最新:** [相談への本人の採否・理由](CONSULTATION_DECISIONS.md)を追加。対象範囲と採用/見送り等を別履歴へ追記し、元の回答を保持する。古い画面の更新や正本変更を検出。新規19件成功、Windows実機は未確認。

**最新:** [案件別の相談保存・履歴](PROJECT_CONSULTATION_HISTORY.md)を追加。相談全文を案件へ明示保存し、未確認・未承認の回答として検索/参照できる。MD保護・再生成・一式バックアップ/復元に接続。新規15件成功、Windows実機は未確認。

**最新:** [案件別相談の根拠選択](PROJECT_CONSULTATION.md)を追加。選んだ品番の進捗・記憶・資料情報を、全文確認とコピー承認を経て手動相談へ渡せる。資料本文解析や自動AI接続は未実装。新規16件成功、Windows実機は未確認。

**最新:** [親案件の進捗・回答催促](PROJECT_PROGRESS.md)を追加。品番×調達先の依頼・受領・辞退・予定日と客先提出状態を確認し、既存の催促確認画面へ進める。診断で新規15件成功、Windows実機は未確認。

**最新:** [既存ToDoの再利用・初期連携](TODO_INTEGRATION.md)を追加。ToDo側は参照のみとし、案件デスクから既存画面を開く入口と、案件の転記文・検索キーを準備できる。完全内包と自動取得/更新は後続。[STATUS.md](STATUS.md)参照。

**前段:** [案件記憶・判断履歴](PROJECT_MEMORY.md)を追加。事実/希望/合意/推測の区別、確認状態と期限、根拠資料、訂正履歴を保持し、選択記憶から手動相談へ進める。Windows実機は未確認。[STATUS.md](STATUS.md)参照。

**前段:** [ローカル分類ルール](LOCAL_CLASSIFICATION.md)を追加。資料から条件を登録し、候補確認または明示した新規取込時の自動分類に使える。本人の分類/解除は上書きしない。PR #20を土台にした追加変更。[STATUS.md](STATUS.md)参照。

**前段:** [データ一式の控え・別フォルダ復元](WORKSPACE_BACKUP.md)を追加。DBと資料・関連履歴をまとめて保全し、既存データを上書きせず復元版を別起動できる。Windows実機は未確認。[STATUS.md](STATUS.md)参照。

**前段:** [メール追跡・ローカル本文検索](MAIL_TRACKING.md)を追加。営業案件へ会話を登録し、受信/送信済みの原本・本文・添付を保全する。schema 11。範囲限定のソース実装で、Windows/Outlook実機確認は後続。[STATUS.md](STATUS.md)が最新進捗の入口。

**前段:** [原本取り込み・未分類・案件資料の保存基盤](LOCAL_DOCUMENT_STORAGE.md)を追加。ファイル投入、内容重複の共用、複数案件参照、分類訂正、MD経過ログ、中断後の回復を実装した。[STATUS.md](STATUS.md)が最新進捗の入口。会社の雛形の復旧待ちでも他機能の開発を続行する。

**Phase 1前半:** [親営業案件・既存見積リンク・移行前保護](PHASE1_PROJECT_FOUNDATION.md)をソース実装（DB schema 10）。最新状態は[STATUS.md](STATUS.md)参照。通常ビルドの資材不足と実機未検証は継続中。

**現在の進捗:** [STATUS.md](STATUS.md) を入口とする。Phase 0は一部完了。手動AI連携のソースを追加したが、自動AI認証・生成とWindows実機は未確認。既存の見積依頼テンプレート欠落により、通常ビルドは失敗する。[実装との差分](GAP_ANALYSIS.md) / [AI連携検証](PHASE0_AI_FEASIBILITY.md) / [開発記録](DEVLOG.md)。

**2026-12-05 統合仕様:** [DECISIONS.md](DECISIONS.md) に確定32項目、追加設計方針、AI追加課金禁止、開発順序を記録。次期設計で優先する。

> **2026-12-05 次期設計:** [VISION.md](VISION.md) と [AGENTS.md](AGENTS.md) を先に参照。従来の見積中心・AI禁止・外部通信なし・日付なし見積ファイル命名は歴史的な既存仕様であり、新規開発では次期設計の要件を優先する。外部AIは利用資格・会社許可を検証するまで無効、追加従量課金への自動切替は禁止。既存の実装・データ・安全規則は維持し、移行を検証する。


見積・案件管理のWindowsデスクトップアプリ（個人用）。仕様と決定事項は `HANDOFF.md`、作業のルールは `CLAUDE.md`。

## 構成
- `src/AnkenDesk.Core` — UI・COMに依存しない業務ロジック（netstandard2.0）
- `src/AnkenDesk.OutlookAccess` — Outlook COM（net48、レイトバインド）
- `src/AnkenDesk.App` — 画面（WinForms、net48）
- `tests/AnkenDesk.Core.Tests` — 単体テスト（xUnit、net8.0）
- `tools/OutlookCheck` — Outlook COM の検証ツール（使い捨て）

## ビルド
Windowsでの配布用ビルドには .NET 8 SDK と、社内配布用に確認済みの見積依頼書 Excel テンプレートが必要。テンプレートは社内に保管し、Gitには入れない。

PowerShellで社内保管先の絶対パスを指定する。従来どおり `src/AnkenDesk.Core/Resources/QuoteRequestTemplate.xlsx` に置く場合は、環境変数の設定は不要。

```powershell
$env:QuoteRequestTemplatePath = 'C:\社内保管\QuoteRequestTemplate.xlsx'
dotnet build AnkenDesk.sln -c Release
dotnet test tests/AnkenDesk.Core.Tests -c Release
dotnet publish src/AnkenDesk.App -c Release -r win-x64 --self-contained false
```

テンプレートが見つからない場合は `ANKEN001` と配置・指定方法が表示される。テストに成功した後、配布物は `src/AnkenDesk.App/bin/Release/net48/win-x64/publish/` の中身一式を使用する。テンプレートはDLLに含まれるため、社内で承認された範囲へ配布する。会社PCで展開し、`AnkenDesk.exe` を実行する。
