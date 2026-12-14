using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace AnkenDesk.Core
{
    /// <summary>取得・保存・案件リンクが全て成功した範囲だけチェックポイントを進める。業務の回答状態には触れない。</summary>
    public static class MailTrackingEngine
    {
        public const int BodyLimit = 128000;
        public static MailSyncResult Sync(AnkenDb db, LocalDocumentStore documents, ITrackingMailSource source,
            string stagingRoot, DateTimeOffset now, int maxCount = 5000)
        {
            if (maxCount < 1 || maxCount > 100000) throw new ArgumentOutOfRangeException(nameof(maxCount));
            var result = new MailSyncResult();
            var scans = new Dictionary<string, MailScanPage>();
            var watches = db.ListMailWatches();
            foreach (var watch in watches.Where(w => w.Enabled))
            {
                try
                {
                    var project = db.GetSalesProject(watch.ProjectId) ?? throw new InvalidDataException("追跡先の案件がありません。");
                    // 別の会話の候補（DECISIONS.md 04）：この案件で登録済みの会話（停止中を含む）は候補にしない
                    var watched = new HashSet<string>(watches.Where(w => w.ProjectId == watch.ProjectId && w.StoreId == watch.StoreId).Select(w => w.ConversationId));
                    var partNumbers = db.ListProjectQuotes(project.Id).Select(q => q.PartNumber)
                        .Concat(db.ListProjectParts(project.Id).Select(p => p.PartNumber)).ToList();
                    var folders = source.TrackingFolders(watch.StoreId);
                    if (folders.Count == 0) throw new InvalidDataException("追跡するフォルダがありません。");
                    foreach (var folder in folders.GroupBy(f => f.FolderId).Select(g => g.First()))
                    {
                        if (folder.StoreId != watch.StoreId || string.IsNullOrEmpty(folder.FolderId))
                            throw new InvalidDataException("追跡フォルダのStoreID/EntryIDが一致しません。");
                        var cursor = db.GetMailScanCursor(watch.Id, folder.FolderId);
                        var since = cursor.HasValue ? cursor.Value.AddDays(-2) : watch.Since;
                        if (since < watch.Since) since = watch.Since;
                        if (now < since) throw new InvalidDataException("開始日時が未来です。時計か取得範囲を確認してください。");
                        var cacheKey = TrackedMailIdentity.Digest(folder.StoreId, folder.FolderId, since.ToString("O"), now.ToString("O"));
                        if (!scans.TryGetValue(cacheKey, out var page))
                        { page = source.Scan(folder, since, now, maxCount); scans.Add(cacheKey, page); }
                        var complete = page.Complete && page.Errors.Count == 0;
                        foreach (var error in page.Errors) result.Errors.Add(folder.Name + ": " + error);
                        if (!page.Complete && page.Errors.Count == 0) result.Errors.Add(folder.Name + ": 走査が未完了のため取得位置を進めません。");
                        var conversation = page.Mails.Where(m => m.ConversationId == watch.ConversationId).ToList();
                        var knownSubjects = conversation.Select(m => m.Subject).Concat(new[] { watch.AnchorSubject }).ToList();
                        var participants = conversation.Where(m => !m.IsSent).Select(m => m.SenderAddress).ToList();
                        foreach (var mail in page.Mails)
                        {
                            if (mail.StoreId != folder.StoreId || mail.FolderId != folder.FolderId)
                            { complete = false; result.Errors.Add("走査中にメールの格納先が変わりました。再取得します。"); continue; }
                            if (mail.ConversationId != watch.ConversationId)
                            {
                                if (!FindCandidate(db, watch, watched, mail, knownSubjects, partNumbers, participants, since, now, result)) complete = false;
                                continue;
                            }
                            try
                            {
                                if (mail.ReadErrors.Count > 0) throw new InvalidDataException(string.Join(" / ", mail.ReadErrors));
                                var at = new DateTimeOffset(mail.ReceivedAt);
                                if (at < since || at > now) continue;
                                if (string.IsNullOrWhiteSpace(mail.InternetMessageId)) result.WeakIdentity++;
                                var already = Archive(db, documents, source, stagingRoot, mail, project, now);
                                if (already) result.AlreadySaved++; else result.Imported++;
                            }
                            catch (Exception ex) when (Recoverable(ex))
                            { complete = false; result.Errors.Add(mail.Subject + ": " + ex.Message); }
                        }
                        if (complete && !db.CompleteMailScan(watch.Id, folder.FolderId, now, watch.Revision))
                            result.Errors.Add("追跡設定が変更されたため取得位置を確定しませんでした。");
                    }
                }
                catch (Exception ex) when (Recoverable(ex)) { result.Errors.Add(watch.AnchorSubject + ": " + ex.Message); }
            }
            return result;
        }

        // 候補なら記録する。記録に失敗したらfalse（取得位置を進めず、次回また調べる）。メールの保存はしない。
        private static bool FindCandidate(AnkenDb db, MailWatch watch, HashSet<string> watched, InboundMail mail, List<string> knownSubjects,
            List<string> partNumbers, List<string> participants, DateTimeOffset since, DateTimeOffset now, MailSyncResult result)
        {
            if (string.IsNullOrWhiteSpace(mail.ConversationId) || watched.Contains(mail.ConversationId) || mail.ReadErrors.Count > 0) return true;
            var at = new DateTimeOffset(mail.ReceivedAt);
            if (at < since || at > now) return true;
            var reasons = MailThreadMatcher.Reasons(mail, knownSubjects, partNumbers, participants);
            if (reasons.Count == 0) return true;
            try
            {
                if (db.RecordMailCandidate(watch.ProjectId, mail, watch.Since, reasons, now)) result.NewCandidates++;
                return true;
            }
            catch (Exception ex) when (Recoverable(ex))
            {
                result.Errors.Add(mail.Subject + "（候補の記録）: " + ex.Message);
                return false;
            }
        }

        private static bool Archive(AnkenDb db, LocalDocumentStore documents, ITrackingMailSource source, string stageRoot,
            InboundMail mail, SalesProject project, DateTimeOffset now)
        {
            var key = TrackedMailIdentity.Key(mail);
            var already = db.PrepareTrackedMail(key, TrackedMailIdentity.Fingerprint(mail), mail.Subject);
            var required = new List<string> { "msg", "body" };
            required.AddRange(mail.Attachments.Select(TrackedMailIdentity.AttachmentKey));
            if (required.Distinct().Count() != required.Count || mail.Attachments.Select(a => a.Index).Distinct().Count() != mail.Attachments.Count) throw new InvalidDataException("添付の識別情報が重複しています。");
            var parts = db.ListTrackedMailParts(key).ToDictionary(p => p.PartKey);
            if (already && required.Any(p => !parts.ContainsKey(p))) throw new InvalidDataException("保存済みメールの資料索引が不足しています。");

            SavePart("msg", mail.Subject + ".msg", path => source.SaveMessage(mail, path));
            SavePart("body", mail.Subject + "_本文.txt", path =>
            {
                var text = source.ReadText(mail, BodyLimit + 1);
                var truncated = text.Length > BodyLimit;
                if (truncated) text = text.Substring(0, BodyLimit);
                var header = "件名: " + mail.Subject + "\n差出人: " + mail.SenderAddress + "\nメール日時: " + mail.ReceivedAt.ToString("O")
                    + "\n本文は検索用の派生データ。原文はMSGを参照。" + (truncated ? "先頭128000文字で省略。" : "") + "\n\n";
                File.WriteAllText(path, header + text, new UTF8Encoding(false));
            });
            foreach (var attachment in mail.Attachments)
            {
                if (attachment.Index <= 0 || attachment.Size < 0) throw new InvalidDataException("添付の番号/サイズが不正です。");
                SavePart(TrackedMailIdentity.AttachmentKey(attachment), attachment.FileName, path => source.SaveFile(mail, attachment.Index, path));
            }
            db.MarkTrackedMailComplete(key);
            return already;

            void SavePart(string partKey, string originalName, Action<string> export)
            {
                var id = TrackedMailIdentity.PartId(key, partKey);
                DocumentReceipt? receipt;
                if (parts.TryGetValue(partKey, out var existing))
                {
                    if (existing.ReceiptId != id.ToString("N")) throw new InvalidDataException("保存済み資料のIDが一致しません。");
                    receipt = documents.FindReceipt(id) ?? throw new InvalidDataException("保存済みの原本がありません。");
                }
                else
                {
                    receipt = documents.FindReceipt(id);
                    if (receipt == null)
                    {
                        var root = Path.GetFullPath(stageRoot); DocumentStoreFiles.CheckAncestors(root); Directory.CreateDirectory(root);
                        var files = new DocumentStoreFiles(root);
                        var relative = key.Substring(0, 16) + "/" + id.ToString("N");
                        files.MakeDirectory(key.Substring(0, 16)); files.MakeDirectory(relative);
                        var name = Sanitizer.FileName(originalName); if (name.Length == 0) name = "資料.bin";
                        name = Sanitizer.FitFileName(files.PathOf(relative), name);
                        var output = files.PathOf(relative + "/" + name);
                        if (!File.Exists(output))
                        {
                            var temp = files.PathOf(relative + "/export-" + Guid.NewGuid().ToString("N") + Path.GetExtension(name));
                            export(temp);
                            using (var flush = new FileStream(temp, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) flush.Flush(true);
                            File.Move(temp, output);
                        }
                        receipt = documents.Receive(output, id, now, mail.ReceivedAt.Date, mail.IsSent ? "メール送信日" : "メール受信日");
                        db.RecordTrackedMailPart(key, partKey, receipt.Id, originalName);
                        try { File.Delete(output); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                    }
                    else db.RecordTrackedMailPart(key, partKey, receipt.Id, originalName);
                }
                documents.AssignInitially(receipt.Id, project, partKey == "msg" || partKey == "body" ? "メール" : "その他", "登録済み会話の追跡", now);
            }
        }
        private static bool Recoverable(Exception ex) => ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException
            || ex is System.Runtime.Serialization.SerializationException || ex is FormatException || ex is ArgumentException || ex is InvalidOperationException || ex is Microsoft.Data.Sqlite.SqliteException || ex is System.Runtime.InteropServices.COMException;
    }
}
