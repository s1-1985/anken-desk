# 営業案件のメール追跡・ローカル本文検索

**後続実装:** [WORKSPACE_BACKUP.md](WORKSPACE_BACKUP.md)でDB・資料保管庫・メール途中領域を含む控えと別フォルダ復元を追加した。以下のバックアップ未実装記述はPR #19時点の記録。

2026-12-05。基点はmain `6da45d9`（PR #18取り込み済み）。ソース実装とダミー検証の記録であり、Windows/Outlook実機での稼働確認ではない。追加課金・AI通信は使用しない。

## 保存済み記憶の根拠から元メールを確認する

記憶一覧で「保存済み根拠資料を確認」を開き、資料を選んで「元メールを確認」を押す。ローカルの記録から件名、資料日と日付の由来、MSG・本文・添付の別、メール一式の保存状況、同名メールを区別する識別キーを表示する。資料日は受領記録の値であり、メールの正確な時刻は表示しない。

選択した記憶の版・案件・根拠原本を再検証し、追跡索引を受領IDで逆引きする。メール識別キーと部位キーから算出した受領IDが一致することも確認する。受領IDの重複・不整合は停止する。手動取込など索引のない資料はその旨を表示し、同名ファイル・同じ件名・同じ内容から推定しない。Outlookの起動、本文や添付の実行、案件の回答状態変更は伴わない。

## 実装した操作

- 案件画面の「メール（会話の保全）」タブ（2026-12-11以降。左メニューの「営業案件のメール追跡」は外した）で開始日（初期値30日前）を選び、クラシックOutlookの選択メールを起点に登録する。確認画面に件名と関連先を表示する。
- 起点と同じStoreIDの既定の受信トレイ・送信済みアイテムから、同じConversationIDのメールだけを保存する。複数会話/複数営業案件を登録できる。同じ起点の再登録は停止状態・開始日・取得位置を変更しない。
- 「今すぐ追跡」、または明示的に有効にした「この画面の表示中、5分ごとに追跡」で実行する。定期追跡は初期OFF。画面非表示時・二重実行時は開始しない。起動時の追補は設定でONにできる（初期OFF、起動中のOutlookだけ使う。[MAIL_STARTUP_CATCHUP.md](MAIL_STARTUP_CATCHUP.md)）。アプリ全体の常駐追跡は未実装。
- MSG、検索用のUTF-8本文、通常添付を既存のローカル原本保管庫へ入れ、案件へ初回関連付けする。メールは「メール」、添付は「その他」。本文は先頭128000文字までとし、省略を明記する。全文・HTML・インライン画像等はMSG原本を参照する。
- 既存の品番見積の回答状態・価格を変更しない。Outlookの送信・移動・削除・カテゴリ変更も行わない。従来の仕分け/手動取込と履歴は維持し、新追跡との横断重複統合は行わない。
- 「資料・未分類」で「未分類のみ」を外すと追跡保存した資料も表示する。「ローカル本文検索」で空白区切りAND検索できる。

## 同一性と再試行

| 項目 | 現実装 |
|---|---|
| 会話の登録 | 営業案件ID + StoreID + ConversationID |
| メールID（優先） | StoreID + Internet Message-ID + 差出人を長さ付き結合してSHA-256 |
| Message-IDなし | StoreID + EntryID。弱い識別として結果に件数表示。移動後に別受領となる可能性あり |
| 部品ID | メールID + MSG/本文/添付番号・名前・サイズから決定的な受領GUIDを生成 |
| 変更検知 | 件名・差出人・送信日時・添付番号/名前/サイズのfingerprint。不一致なら自動上書きを停止 |
| 再取得範囲 | フォルダごとの成功位置から2日前まで重ねる。指定開始日より前へは戻らない |
| 成功位置 | 走査完了、識別情報取得、対象の全原本保全と関連付け/MD更新が成功してからUTCで確定 |

件名・受信時刻だけでは同一判定しない。COMの取得にはStoreIDとEntryIDを両方指定し、Message-IDと取得時メタデータも保存直前に再確認する。fingerprintは本文全文のハッシュではなく、Outlook上で本文だけを編集した場合の検知を保証しない。保存済み原本は改変しない。

途中で添付が失敗しても、MSG/本文の保存済み部品は再利用する。原本受領後・DB索引記録前に中断した場合も、決定的な受領IDから回収する。既存受領のハッシュを検証し、紛失/破損時は成功にしない。本人の分類訂正・関連解除は再取得で上書きしない。設定のrevisionが走査中に変わったら旧走査の成功位置を確定しない。

フォルダ全体の指定期間を走査するため、他の会話も取得件数上限に含む。初期5000件、画面で最大100000件。上限/COM読取/保存エラーがあれば、その範囲の成功位置を進めない。単に再試行するだけでは上限超過は解消しないため、表示エラーを確認し、上限を増やすか開始日を見直す。取り込み済み資料は維持する。

## 保存と互換性

schema 10から11へ4表（mail_watch / tracked_mail / tracked_mail_part / mail_scan_cursor）を追加する。親営業案件・既存見積・既存mail_logの列/意味は変えない。移行直前の必須SQLiteスナップショット、単一トランザクション、失敗時停止を継続する。schema 11を旧実行ファイルへ直接渡さず、旧版へ戻す際は移行前控えを使う。[移行保護の説明](PHASE1_PROJECT_FOUNDATION.md)。

原本/受領/案件リンクは [LOCAL_DOCUMENT_STORAGE.md](LOCAL_DOCUMENT_STORAGE.md) の形式1を継続する。DBには索引・取得位置を保存する。書き出し中のファイルは `%LocalAppData%/AnkenDesk/mail-staging` に一時保全し、受領確定後は自身の作った確定コピーだけを片付ける。失敗した書き出しは残す。別のWorkspaceへ切り替えた場合、索引だけで保存済み扱いにせず、原本不足として停止する。

DBの日次控えだけでは資料保管庫・関連履歴を復元できない。完全バックアップは後続。現時点で運用控えを取るならアプリを停止し、DB、資料保管庫、一時保全領域を一緒に保全する。

## 検索の対象と上限

ローカル保管庫の元ファイル名と、UTF-8/BOM付きUTF-16の `.txt/.md/.csv/.log/.eml` 本文を検索する。本文検索は1ファイル1MiB以下・先頭131072文字まで、結果は最大200受領。制限件数・本文対象外・エラーを画面表示する。本文を読む前にハッシュを照合し、検索だけで原本は更新しない。同内容でも受領は別に表示する。

**2026-12-11追加（Claude）:** Word・Excel・PowerPointの2007以降の形式（`.docx/.docm/.xlsx/.xlsm/.pptx/.pptm`）も本文を検索する。1ファイル20MiB以下、展開後のXMLは合計64MiBまで、本文は先頭131072文字まで。詳細は[OFFICE_TEXT_SEARCH.md](OFFICE_TEXT_SEARCH.md)。

Shift-JISのテキストも本文を検索する（同書）。PDFも、文字を持つものは本文を検索する（1ファイル30MiB以下、同書）。旧Office形式（doc/xls/ppt）/MSGの内部解析・OCR・暗号化PDF・EUC-JP・MIMEのデコード・引用除去・検索順位付けは未実装。対応外形式、パスワード付きのOffice文書、暗号化PDF、文字を持たないPDFはファイル名だけで検索する。MSGの検索は別保存した本文を使う。文字コード不正/バイナリ/原本改変はエラーとして示す。全文を保証する画面名にはしていない。

## 検証

Linux、.NET SDK 8.0.428。会社メール・実在名・業務データ・AI認証は使用していない。

通常ビルドは既存テンプレート欠落のCS1566のまま。一時コピーだけEmbeddedResource行を除外し、solution全体をコンパイルした。既存警告5件。仮テンプレートや恒久除外はコミットせず、診断生成物を配布しない。

診断テストは、比較元303件と変更版327件を同条件で比較する。結果はSTATUS.md参照。初回の比較元の並列実行で、既存のClearAllPoolsが他クラスの接続へ干渉するObjectDisposedExceptionを1件観測した。診断コピーの出力先にだけxunit.runner.json（parallelizeTestCollections=false）を置いて直列比較し、成否を照合した。本番/テスト設定へこの診断変更は追加していない。

新規24件は、安定ID/弱いID、再取得、部分失敗、走査上限、メタデータ不正、変更検知、二案件共用、本人訂正の保持、停止/再開/範囲変更の競合、送信済み、本文省略、破損検出、DB索引回復、タイムゾーン/境界、添付同名別番号、v10移行前控え、検索AND/文字コード/対象外/上限/整合性/重複原本を確認する。

## 未完了と次の作業

1. クラシックOutlook実機で、複数ストア・Exchange/PST・COMエラー/ダイアログ・送信済み・移動時のID変化を検証する。新しいOutlookは対象外。
2. 独自振り分けフォルダ選択、全画面での定期追跡、進捗/キャンセル、ページ分割を追加する。2日以上遅れて届いた古い日時のメールや対象外へ移動済みメールは現方式で漏れ得る。開始日の再設定で対象期間を戻せるが、対象フォルダは増えない。
3. In-Reply-To/References・複数品番の部分回答・自動分類規則・下書き返信は後続。今回の保存を回答完了とみなさない。別会話の候補は2026-12-14に追加（[MAIL_THREAD_CANDIDATES.md](MAIL_THREAD_CANDIDATES.md)）。起動時の追補は2026-12-14に追加（[MAIL_STARTUP_CATCHUP.md](MAIL_STARTUP_CATCHUP.md)）。
4. 保管庫とDBの完全バックアップ/復元、業務MD記憶の安全更新を進める。
5. Plus内の公式AI接続PoCは [PHASE0_AI_FEASIBILITY.md](PHASE0_AI_FEASIBILITY.md) の未実証条件を継続。APIキー・従量課金への切替は行わない。

## COMの一次資料（2026-12-05確認）

- [Microsoft: PidTagInternetMessageId](https://learn.microsoft.com/en-us/office/client-developer/outlook/mapi/pidtaginternetmessageid-canonical-property)
- [Microsoft: NameSpace.GetItemFromID（StoreID引数）](https://learn.microsoft.com/en-us/office/vba/api/outlook.namespace.getitemfromid)
- [Microsoft: EntryIDs and StoreIDs](https://learn.microsoft.com/en-us/office/vba/outlook/how-to/items-folders-and-stores/working-with-entryids-and-storeids)
- [Microsoft: Store.GetDefaultFolder](https://learn.microsoft.com/en-us/office/vba/api/Outlook.Store.GetDefaultFolder)
- [Microsoft: Items.Sort](https://learn.microsoft.com/en-us/office/vba/api/outlook.items.sort)
