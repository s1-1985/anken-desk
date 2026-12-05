using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using AnkenDesk.Core;

namespace AnkenDesk.OutlookAccess
{
    public sealed partial class OutlookInbox
    {
        public IReadOnlyList<MailFolderScope> TrackingFolders(string storeId)
        {
            var result = new List<MailFolderScope>();
            dynamic? store = null;
            try
            {
                store = _ns!.GetStoreFromID(storeId);
                foreach (var id in new[] { OlFolderInbox, OlFolderSent })
                {
                    dynamic? folder = null;
                    try
                    {
                        folder = store.GetDefaultFolder(id);
                        if (folder == null) throw new InvalidOperationException("受信/送信済みの既定フォルダがありません。");
                        result.Add(new MailFolderScope { StoreId = (string)folder.StoreID, FolderId = (string)folder.EntryID,
                            Name = (string)folder.FolderPath, IsSent = id == OlFolderSent });
                    }
                    finally { Release(folder); }
                }
            }
            finally { Release(store); }
            return result;
        }

        public MailScanPage Scan(MailFolderScope scope, DateTimeOffset since, DateTimeOffset until, int maxCount)
        {
            if (maxCount < 1) throw new ArgumentOutOfRangeException(nameof(maxCount));
            var page = new MailScanPage();
            dynamic? folder = null; dynamic? items = null;
            try
            {
                folder = _ns!.GetFolderFromID(scope.FolderId, scope.StoreId);
                items = folder.Items;
                items.Sort(scope.IsSent ? "[SentOn]" : "[ReceivedTime]", true);
                int count = items.Count;
                for (var i = 1; i <= count; i++)
                {
                    dynamic? item = null;
                    try
                    {
                        item = items[i];
                        if ((int)item.Class != OlMailClass) continue;
                        var date = scope.IsSent ? (DateTime)item.SentOn : (DateTime)item.ReceivedTime;
                        var instant = new DateTimeOffset(date);
                        if (instant < since) break;
                        if (instant > until) continue;
                        if (page.Mails.Count >= maxCount)
                        { page.Complete = false; page.Errors.Add("件数上限に達しました。上限または開始範囲を見直してください。"); break; }
                        var mail = ReadMail(item, date, true);
                        mail.IsSent = scope.IsSent;
                        if (mail.ReadErrors.Count > 0) { page.Complete = false; page.Errors.Add("メールの情報を一部取得できませんでした。"); }
                        page.Mails.Add(mail);
                    }
                    catch (COMException ex) { page.Complete = false; page.Errors.Add("項目 " + i + ": " + ex.Message); }
                    finally { Release(item); }
                }
            }
            finally { Release(items); Release(folder); }
            return page;
        }

        public void SaveMessage(InboundMail mail, string path)
        {
            dynamic? item = null;
            try { item = GetTrackedItem(mail); item.SaveAs(path, OlMsg); }
            finally { Release(item); }
        }
        public void SaveFile(InboundMail mail, int attachmentIndex, string path)
        {
            dynamic? item = null; dynamic? attachments = null; dynamic? attachment = null;
            try { item = GetTrackedItem(mail); attachments = item.Attachments; attachment = attachments[attachmentIndex]; attachment.SaveAsFile(path); }
            finally { Release(attachment); Release(attachments); Release(item); }
        }
        public string ReadText(InboundMail mail, int maxChars)
        {
            dynamic? item = null;
            try
            {
                item = GetTrackedItem(mail); var text = (string)item.Body ?? "";
                return text.Length > maxChars ? text.Substring(0, maxChars) : text;
            }
            finally { Release(item); }
        }

        private dynamic GetTrackedItem(InboundMail mail)
        {
            dynamic item = _ns!.GetItemFromID(mail.EntryId, mail.StoreId);
            try
            {
                if (!string.IsNullOrWhiteSpace(mail.InternetMessageId))
                {
                    var actual = ReadMapiString(item, "0x1035001F");
                    if (actual.Length == 0) actual = ReadMapiString(item, "0x1035001E");
                    if (actual.Trim() != mail.InternetMessageId.Trim()) throw new InvalidOperationException("対象メールの識別情報が変更されました。再取得してください。");
                }
                InboundMail current = ReadMail(item, mail.ReceivedAt, true);
                if (current.ReadErrors.Count > 0 || TrackedMailIdentity.Key(current) != TrackedMailIdentity.Key(mail)
                    || TrackedMailIdentity.Fingerprint(current) != TrackedMailIdentity.Fingerprint(mail))
                    throw new InvalidOperationException("保存中にメールの情報が変更されました。再取得してください。");
                return item;
            }
            catch { Release(item); throw; }
        }

        private static string ReadMapiString(dynamic item, string tag)
        {
            dynamic? accessor = null;
            try { accessor = item.PropertyAccessor; return accessor.GetProperty("http://schemas.microsoft.com/mapi/proptag/" + tag) as string ?? ""; }
            catch (COMException) { return ""; }
            finally { Release(accessor); }
        }
    }
}
