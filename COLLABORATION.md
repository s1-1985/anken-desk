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

### 2026-12-11 Claude：PDFの本文検索（作業中）

- 作業範囲：資料保管庫のローカル本文検索で、PDFの文字を読めるようにする。変更は`src/AnkenDesk.Core/`の新しい抽出クラスと検索への接続、テスト、仕様書。画面（App）は変えない。新しいパッケージは追加しない。
- やらないこと：画像だけのPDF（スキャン）のOCR、暗号化PDF、AI・外部通信。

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
