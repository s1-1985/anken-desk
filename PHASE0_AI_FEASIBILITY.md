# Phase 0 — ChatGPT Plus契約内のAI連携検証

検証日: 2026-12-05（日本時間）。上位仕様: [DECISIONS.md](DECISIONS.md)。

## 判断

［確実］公式にChatGPTプラン利用を認可する仕組みは存在する。ただし案件デスクでの認証・推論成功は**未実証**。現段階では自動AI接続を実装・有効化せず、通信しない手動連携を先行する。APIキー、従量課金、クレジット購入、他課金経路への切替を追加していない。

［確実］公式DevKitは非商用限定で、勤務先の業務目的での開発・テスト・運用も非商用の定義から除外する。個人で使うアプリだから採用できるとは判断しない。SDKやサンプルのコードを本リポジトリへコピーしていない。この制約はDevKitについての確認であり、すべての公式接続方式が利用不可という結論ではない。

［可能性が高い］公式認可を受ける独自クライアント、またはCodex app-serverを介する構成は追加検証の候補となる。Codex本体のLICENSEはApache-2.0だが、サービス利用資格、OAuth、会社許可はそれぞれ別に確認する必要がある。単に既存のCodex認証ファイルを転用する方式は採用しない。

## 公式資料で確認できた範囲

| 項目 | 確認結果 | 本プロジェクトの判断 |
|---|---|---|
| 対象 | 対象のPlus/Pro、ローカル個人プロジェクト等に公式プラン利用経路がある | 当人の利用資格は未確認 |
| 認証 | 本人確認とプラン使用権限は別。`chatgpt.tokens.use.direct`等の付与確認が必要 | ログイン成功だけで接続済みとしない |
| 推論 | OAuthによるResponses経路。通常のAPIキー課金とは認可経路が異なる | URLに`api`を含むかではなく課金・認可方式で判定 |
| 利用枠 | 制限・資格・通信エラーを返す。エラーで自動的に他課金へ切り替えない | 上限時は停止。購入誘導・有料フォールバックを実装しない |
| 機能制限 | HTTPではストリーム、非保存、履歴の明示送付等の制約あり。音声文字起こし等は非対応 | 32要件すべてをこの経路だけで実現できるとは扱わない |
| DevKit | Node.js SDK、サンプルはmacOS向け。非商用ライセンス | WinForms/net48へそのまま導入しない |
| Codex app-server | 独自OAuth資格を渡す公式例あり。モデル一覧だけでは利用資格の実証にならない | 候補として残す。SDK制約を理由に自動連携全体を断念しない |
| APIクレジット特典 | 別のPro/Business向け特典 | Plus契約内連携の代替に使わない |

## 実施したこと・していないこと

- 実施: 公式資料、DevKit README/LICENSE、Codex LICENSE、既存コードを確認した。手動連携の準備・確認・記録処理をダミーの単体テストで検証した。
- 未実施: 案件デスク固有のOAuth登録、本人のブラウザ認証、モデル取得、外部生成、構造化応答の実サービス検証、実際の枠超過、Windows/FortiGuard下の接続。
- 既存の開発エージェントの資格情報を調査・読み出し・流用していない。実メール、図面、価格を外部送信していない。
- 手動連携のテストは外部生成PoCの成功を意味しない。Phase 0は一部完了である。

## 初期方式として実装した手動連携

左メニュー「AI相談（手動連携）」から利用する。

1. 相談内容と必要な参考情報を本人が入力する。DB・原本・メールからの自動抽出は行わない。
2. コピー対象の全文を表示する。内容と外部送信許可の確認後にだけクリップボードへコピーする。
3. 本人が既存契約のChatGPTへ貼り付け、回答をアプリへ貼り戻す。
4. 相談ID・作成日時・回答記録日時・コピー対象全文・回答をUTF-8のMDに新規保存する。回答は未確認・未承認と明記し、自動実行しない。

アプリから外部への通信処理はない。コピー後のChatGPT上の操作・契約状態は本人の操作範囲で、アプリは検証しない。モデル、利用量、残枠、貼り戻し回答の出所は不明として記録する。

保存は同一ディレクトリの一時ファイルをフラッシュした後で新規名へ移す。既存ファイルを上書きしない。画面を離れる前の明示保存が必要。案件への自動紐付け、相談の再読込、記憶索引、自動的な経過ログ連携は後続段階である。

### 相談の定型文（2026-12-17）

手動AI相談の「相談内容」タブから「定型文…」を開く。自由相談、案件の相談準備、記憶から開いた相談で共通。標準の「案件の整理」「返信の下書き」「価格改定の説明」を選ぶか、「新規登録…」で名前と文面を指定する。「相談内容に追加」は入力済みの内容の末尾に文面を加える。その後は従来と同じく、全文と外部へ渡す許可を確認してからコピーする。

本人が登録した文面は同じ画面で編集・削除できる。保存先は現在のデータ領域のDB設定で、一式バックアップに含まれる。定型文への保存対象は登録画面の名前と本文。参考情報、回答、コピー承認はそれぞれ元の相談に属する。

## 次の公式接続PoCの合格条件（未実施）

業務用クライアントで許容される実装・利用条件を確認してから行う。DevKitの業務利用許諾を取得したという事実はない。独自実装でも利用資格の確認は省略しない。

| 順序 | ダミー検証 | 合格条件・記録 |
|---|---|---|
| 1 | 依存コード・サービス利用条件・Windows実行要件を確定 | 出典、版、採用理由をMDへ記録。課金設定は変更しない |
| 2 | 案件デスク専用の公式OAuth認証 | state/nonce/PKCE、本人・発行者・宛先・権限検証。秘密はOS保護しGit/ログへ残さない |
| 3 | モデル取得と短文生成 | `DUMMY-001`等のみ。完了イベントと非空の回答を確認。完了前を成功としない |
| 4 | ダミー分類の構造化応答 | 参照ID・分類候補をローカルで検証。未知ID・不正パス・実行命令を拒否 |
| 5 | 同意拒否・失効・401/403/429/503・途中切断 | モックと実サービス結果を区別。未完了応答を採用しない。購入や課金切替を起こさない |
| 6 | 利用枠・会社許可・外部送信対象 | 正確な枠が取れなければ不明。会社の情報送信許可は認証成功と別に確認 |

認証や許諾の未成立をローカル基盤開発全体の停止理由にしない。実業務データの送信は別承認である。

## 参照した一次資料

すべて2026-12-05に取得。将来の実装前に再確認する。

- [Sign in with ChatGPT cookbook](https://developers.openai.com/cookbook/articles/sign-in-with-chatgpt)
- [Quickstart](https://developers.openai.com/siwc/quickstart)
- [Preview limitations](https://developers.openai.com/siwc/token-sharing-open-source/preview-limitations)
- [Errors and recovery](https://developers.openai.com/siwc/token-sharing-open-source/errors-and-recovery)
- [Models and inference](https://developers.openai.com/siwc/token-sharing-open-source/models-and-inference)
- [Codex app-server](https://developers.openai.com/siwc/token-sharing-open-source/codex-app-server)
- [DevKit README](https://github.com/openai/sign-in-with-chatgpt-devkit/blob/main/README.md)（取得時blob: `15eb8a72c94e8bb3afba3b809dc4639777bb9fd4`）
- [DevKit LICENSE](https://github.com/openai/sign-in-with-chatgpt-devkit/blob/main/LICENSE)（取得時blob: `f27a6ee381e19380b09a4267a703525e678a6761`）
- [Codex LICENSE](https://github.com/openai/codex/blob/main/LICENSE)
- [API credits for ChatGPT subscribers](https://developers.openai.com/api/docs/guides/chatgpt-api-credits)
