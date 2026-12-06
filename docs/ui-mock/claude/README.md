# UIモック（Claude版）

2026-12-06作成。Claude Designタイプのartifactで描いた画面の原本。実装済みを意味しない。

| 画面 | ファイル |
|---|---|
| ホーム | `home/Main.dc.html` |
| 営業案件一覧 | `list/List.dc.html` |
| 案件詳細（概要・時系列・メール・資料・見積・AI相談のタブ） | `detail/Detail.dc.html` |
| 未分類キュー | `triage/Triage.dc.html` |
| 設定（保存先・Outlook・AI連携と外部送信・自動処理・バックアップ） | `settings/Settings.dc.html` |
| ホームの表示（項目の表示/非表示と並べ替え） | `home-config/HomeConfig.dc.html` |
| 記憶の記録・訂正 | `memory-edit/MemoryEdit.dc.html` |
| 記憶・資料（案件の記憶／共通知識ライブラリ） | `memory/Memory.dc.html` |
| ToDo連携（既存ToDoを開く入口と、転記用文面の準備） | `todo/Todo.dc.html` |
| 検索 | `search/Search.dc.html` |
| AI相談（全体・手動連携の4段階） | `ai-consult/AiConsult.dc.html` |

- `canvas.json`: 全画面の配置と、WinForms対応の実装メモ（付箋）。artifact上ではHTMLが全て同じ階層（`project/`）に置かれていた。ここでは閲覧しやすいよう画面別に分けている。
- `*.dc.html`は`support.js`を前提とするため、単体ではブラウザで正しく開けない。見た目の確認は公開artifact上で行った。画像は後日追加する。
- 表示している取引先名・案件名・金額・日付はすべてダミー。実データは含まない。
- 配色・フォントは`src/AnkenDesk.App/UiStyle.cs`に合わせている。
- アプリ名は、モック上では仮に「Kern（ケルン）」とした（登山道の道標cairnと、ドイツ語で「核」を意味するKernの二重の意味）。2026-12-06の相談で候補から選んだ段階で、正式採用ではない。コード上の名前`AnkenDesk`は変更していない。
- 他AIが作った案と比較できるよう、`docs/ui-mock/`配下に作成者別のフォルダで置く。
- ToDoの正本は既存のToDoアプリ（`TODO_INTEGRATION.md`）。ホームと案件詳細のToDo欄は入口のボタンだけで、一覧は表示しない。案件のキー`[案件デスク:ID]`は既存タスクにも使われているため、アプリ名を変えても文字列は変えない。
- 未作成: 見積（既存画面を継承）、メール追跡（既存）、独自プロンプトの登録・編集、相談の案件への紐付け。
