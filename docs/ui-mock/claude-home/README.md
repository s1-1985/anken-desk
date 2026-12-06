# UIモック: ホーム画面（Claude版）

2026-12-06作成。Claude Designタイプのartifactで描いたホーム画面の原本。

- 用途: 次期設計（DECISIONS.md・UI_DESIGN.md）のホームを、WinFormsで実装できる範囲の標準コントロールで描いた案。実装済みを意味しない。
- ファイル: `Main.dc.html`（画面本体。Design Component形式）、`canvas.json`（キャンバス配置とWinForms対応メモ）。
- 閲覧: 公開サービス上のartifactで表示する。`Main.dc.html`は`support.js`を前提とするため、単体ではブラウザで正しく開けない。確認用の画像は後日追加する。
- 表示している取引先名・案件名・数字はすべてダミー。実データは含まない。
- 配色・フォントは`src/AnkenDesk.App/UiStyle.cs`に合わせている。
- 他AIが作った案と比較できるよう、`docs/ui-mock/`配下に作成者別のフォルダで置く。
