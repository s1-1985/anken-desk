# 開発AIへの共通指示

**共同開発（2026-12-11〜）:** ClaudeとChatGPTが並行して開発する。着手前・着手時・終了時の手順と引き継ぎ記録は [COLLABORATION.md](COLLABORATION.md) に従う。開いているPRを着手中の宣言とみなし、同じファイルを大きく変える作業は避ける。

**必読・最新決定:** [DECISIONS.md](DECISIONS.md) を最初に読み、32項目の確定仕様と追加課金禁止を次期開発の優先要件とする。
進捗・検証結果は [STATUS.md](STATUS.md)、要件差分は [GAP_ANALYSIS.md](GAP_ANALYSIS.md)、AI方式の根拠・未実証条件は [PHASE0_AI_FEASIBILITY.md](PHASE0_AI_FEASIBILITY.md)、経緯は [DEVLOG.md](DEVLOG.md) を確認する。テンプレート欠落を仮ファイルで埋めて配布・検証成功としない。
開始時に README.md、VISION.md、ARCHITECTURE.md、DATA_MANAGEMENT.md、OUTLOOK.md、MEMORY.md、AI_INTEGRATION.md、AI_AGENT.md、UI_DESIGN.md、ROADMAP.md および従来の HANDOFF.md / CLAUDE.md を読む。
2026-12-05の新要求は従来の「AI禁止・外部通信なし」「新規見積PDFには日付なし」等の矛盾箇所を次期設計として置き換える。既存実装を変更済みと扱わない。他の確定事項・安全ルールは維持。未確認の仕様は提案として区別し、不可逆な移行や外部送信は事前承認。
業務データ・実在取引先・実品番・実価格・メール・記憶MD・認証情報をGitへ追加しない。公開リポジトリであるため特に注意。ダミーのみ。既存実データへのアクセスは明示許可が必要。
既存コードとテストを確認し、小さなPRで開発。移行と互換性をテスト。事実と推論を分け、検証環境と未検証事項を記録。開発記録はGit、業務記憶はローカルに分離する。

**ToDoの追加指示（2026-12-06）:** 稼働中の`s1-1985/ToDo`の設計・スマホ同期を流用し、別のタスク正本や置換アプリを作らない。ToDo側は今回読取参照のみ。非公開コード/UID/Firebase設定/本番URL/実タスクをこの公開リポジトリへ転記しない。完全内包・直接同期の未完条件は[TODO_INTEGRATION.md](TODO_INTEGRATION.md)を確認する。

**相談保存の形式互換性:** [PROJECT_CONSULTATION_HISTORY.md](PROJECT_CONSULTATION_HISTORY.md)のVersion 1はコピー全文の再構成一致を検証する。ManualAiExchangeの書式変更時は既存形式を維持するか明示移行を設計し、過去相談を新しい文で黙って再生成しない。回答は未確認・未承認であり、保存で採用済みに変更しない。

**相談判断の参照:** [CONSULTATION_DECISIONS.md](CONSULTATION_DECISIONS.md)は原相談JSONのバイト列SHA-256へ判断を固定する。相談形式/JSON移行時は判断参照も含めて明示設計し、異なる本文へ自動付替えしない。本人の採否は対象範囲だけの方針判断で、事実確定・合意・実行済みとは分ける。

**判断由来の記憶:** [DECISION_MEMORY_DRAFTS.md](DECISION_MEMORY_DRAFTS.md)の任意DecisionSourceは相談と判断JSONの両バイト列SHAへ固定する。編集/コピー/移行で落とさず、古い版で省略された場合は初回履歴から参照を継承する。事実や合意の確定に使わず、後日の判断変更を自動で記憶へ上書きしない。

**統合後の基点:** PR #30で積み上げをmainへ取り込み済み。以後は最新mainから分岐し、main向けの小さいPRを基本とする。記憶からの読取専用出典確認は[MEMORY_EVIDENCE_NAVIGATION.md](MEMORY_EVIDENCE_NAVIGATION.md)参照。
