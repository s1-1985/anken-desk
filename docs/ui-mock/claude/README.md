# UIモック（Claude版）

2026-12-06作成。Claude Designタイプのartifactで描いた画面の原本。実装済みを意味しない。

| 画面 | ファイル |
|---|---|
| ホーム | `home/Main.dc.html` |
| 営業案件一覧 | `list/List.dc.html` |
| 案件詳細（概要・時系列・メール・資料・見積・AI相談のタブ） | `detail/Detail.dc.html` |
| 未分類キュー | `triage/Triage.dc.html` |
| 設定（保存先・Outlook・AI連携と外部送信・自動処理・バックアップ） | `settings/Settings.dc.html` |

- `canvas.json`: 全画面の配置と、WinForms対応の実装メモ（付箋）。artifact上ではHTMLが全て同じ階層（`project/`）に置かれていた。ここでは閲覧しやすいよう画面別に分けている。
- `*.dc.html`は`support.js`を前提とするため、単体ではブラウザで正しく開けない。見た目の確認は公開artifact上で行った。画像は後日追加する。
- 表示している取引先名・案件名・金額・日付はすべてダミー。実データは含まない。
- 配色・フォントは`src/AnkenDesk.App/UiStyle.cs`に合わせている。
- アプリ名は、モック上では仮に「Kern（ケルン）」とした（登山道の道標cairnと、ドイツ語で「核」を意味するKernの二重の意味）。2026-12-06の相談で候補から選んだ段階で、正式採用ではない。コード上の名前`AnkenDesk`は変更していない。
- 他AIが作った案と比較できるよう、`docs/ui-mock/`配下に作成者別のフォルダで置く。
- 未作成: 戦略・課題の編集画面、記憶・資料の画面、ToDo、検索、ホーム項目の表示/非表示の設定。
