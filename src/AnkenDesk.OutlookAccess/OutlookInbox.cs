using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using AnkenDesk.Core;

namespace AnkenDesk.OutlookAccess
{
    /// <summary>起動中のOutlookにだけつなぐ指定で、Outlookが起動していなかった。</summary>
    public sealed class OutlookNotRunningException : InvalidOperationException
    {
        public OutlookNotRunningException() : base("Outlookが起動していません。") { }
    }

    /// <summary>
    /// クラシック版Outlookの受信箱を読む（COM、レイトバインド）。読むだけで、メールを動かしたり消したりしない。
    /// 1つの失敗で全体を止めない（PDFsorterの MailScanner と同じ作法）。
    /// COM参照は必ず解放する。自分で起動したOutlookだけ、終了時にQuitする。1つのインスタンスは、1つのスレッド（STA）の中で使い切る。
    /// </summary>
    public sealed partial class OutlookInbox : IMailInbox, ITrackingMailSource
    {
        private const int OlFolderInbox = 6;
        private const int OlFolderSent = 5;
        private const int OlMailClass = 43;
        private const int OlByValue = 1;
        private const int OlMsg = 3;

        // 署名の画像などの、本文に埋め込まれた画像。取り込みの候補から外す。
        private static readonly Regex InlineImageName = new Regex(@"^image\d+\.(png|jpe?g|gif|bmp)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex ImageExtension = new Regex(@"\.(png|jpe?g|gif|bmp)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private dynamic? _app;
        private dynamic? _ns;
        private bool _startedByUs;
        private bool _keepOpen; // 返信の下書きを開いたときは、自分で起動したOutlookでも閉じない

        public OutlookInbox() : this(false)
        {
        }

        /// <param name="attachOnly">trueなら、起動中のOutlookにだけつなぐ。起動していなければ <see cref="OutlookNotRunningException"/>（Outlookを起動しない）。</param>
        public OutlookInbox(bool attachOnly)
        {
            try
            {
                _app = Marshal.GetActiveObject("Outlook.Application");
            }
            catch (COMException)
            {
                if (attachOnly)
                {
                    throw new OutlookNotRunningException();
                }

                var type = Type.GetTypeFromProgID("Outlook.Application");
                if (type == null)
                {
                    throw new InvalidOperationException("Outlook（デスクトップ版）が見つかりません。");
                }

                _app = Activator.CreateInstance(type);
                _startedByUs = true;
            }

            _ns = _app!.GetNamespace("MAPI");
        }

        public IReadOnlyList<InboundMail> ListRecent(int days, int maxCount, bool sent = false)
        {
            var result = new List<InboundMail>();
            var since = DateTime.Now.AddDays(-days);
            dynamic? folder = null;
            dynamic? items = null;
            try
            {
                folder = _ns!.GetDefaultFolder(sent ? OlFolderSent : OlFolderInbox);
                items = folder.Items;
                items.Sort(sent ? "[SentOn]" : "[ReceivedTime]", true);
                int n = items.Count;
                for (var i = 1; i <= n && result.Count < maxCount; i++)
                {
                    dynamic? item = null;
                    try
                    {
                        item = items[i];
                        if ((int)item.Class != OlMailClass)
                        {
                            continue;
                        }

                        var received = sent ? (DateTime)item.SentOn : (DateTime)item.ReceivedTime;
                        if (received < since)
                        {
                            break;
                        }

                        InboundMail mail = ReadMail(item, received);
                        mail.IsSent = sent;
                        result.Add(mail);
                    }
                    catch (COMException)
                    {
                        // 読めないメールは飛ばす。
                    }
                    finally
                    {
                        Release(item);
                    }
                }
            }
            finally
            {
                Release(items);
                Release(folder);
            }

            return result;
        }

        public void SaveAttachment(string entryId, int attachmentIndex, string path)
        {
            dynamic? item = null;
            dynamic? atts = null;
            dynamic? att = null;
            try
            {
                item = _ns!.GetItemFromID(entryId);
                atts = item.Attachments;
                att = atts[attachmentIndex];
                att.SaveAsFile(path);
            }
            finally
            {
                Release(att);
                Release(atts);
                Release(item);
            }
        }

        public IReadOnlyList<InboundMail> GetSelected(int maxCount)
        {
            var result = new List<InboundMail>();
            dynamic? explorer = null;
            dynamic? selection = null;
            try
            {
                explorer = _app!.ActiveExplorer();
                if (explorer == null)
                {
                    return result;
                }

                selection = explorer.Selection;
                int n = selection.Count;
                for (var i = 1; i <= n && result.Count < maxCount; i++)
                {
                    dynamic? item = null;
                    try
                    {
                        item = selection[i];
                        if ((int)item.Class != OlMailClass)
                        {
                            continue;
                        }

                        DateTime received;
                        try
                        {
                            received = (DateTime)item.ReceivedTime;
                        }
                        catch (COMException)
                        {
                            received = (DateTime)item.SentOn; // 送信済みのメールには受信日時が無い
                        }

                        result.Add(ReadMail(item, received));
                    }
                    catch (COMException)
                    {
                        // 読めない項目は飛ばす。
                    }
                    finally
                    {
                        Release(item);
                    }
                }
            }
            catch (COMException)
            {
                // Outlookの画面が無い、など。何も返さない。
            }
            finally
            {
                Release(selection);
                Release(explorer);
            }

            return result;
        }

        public bool AddCategory(string entryId, string category)
        {
            dynamic? item = null;
            try
            {
                item = _ns!.GetItemFromID(entryId);
                var current = ((string)item.Categories) ?? "";
                var names = current.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var n in names)
                {
                    if (string.Equals(n.Trim(), category, StringComparison.OrdinalIgnoreCase))
                    {
                        return true; // もう付いている
                    }
                }

                item.Categories = current.Trim().Length == 0 ? category : current.Trim() + ", " + category;
                item.Save();
                return true;
            }
            catch (COMException)
            {
                return false; // 見つからない、読み取り専用のフォルダ、など
            }
            finally
            {
                Release(item);
            }
        }

        public string? GetConversationId(string entryId)
        {
            dynamic? item = null;
            try
            {
                item = _ns!.GetItemFromID(entryId);
                var id = (string)item.ConversationID;
                return string.IsNullOrEmpty(id) ? null : id;
            }
            catch (COMException)
            {
                return null; // 見つからない（移動・削除された）、会話IDが取れない
            }
            finally
            {
                Release(item);
            }
        }

        public string ReadBody(string entryId, int maxChars)
        {
            dynamic? item = null;
            try
            {
                item = _ns!.GetItemFromID(entryId);
                var body = (string)item.Body;
                return body != null && body.Length > maxChars ? body.Substring(0, maxChars) : (body ?? "");
            }
            finally
            {
                Release(item);
            }
        }

        public void SaveAsMsg(string entryId, string path)
        {
            dynamic? item = null;
            try
            {
                item = _ns!.GetItemFromID(entryId);
                item.SaveAs(path, OlMsg);
            }
            finally
            {
                Release(item);
            }
        }

        public void Dispose()
        {
            var app = _app;
            var ns = _ns;
            _app = null;
            _ns = null;

            if (app != null && _startedByUs && !_keepOpen)
            {
                try
                {
                    app!.Quit();
                }
                catch (COMException)
                {
                }
            }

            Release(ns);
            Release(app);
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        // ---- 内部 ----

        private static InboundMail ReadMail(dynamic item, DateTime received, bool strict = false)
        {
            var mail = new InboundMail
            {
                EntryId = (string)item.EntryID,
                Subject = SafeString(() => (string)item.Subject),
                SenderName = SafeString(() => (string)item.SenderName),
                SenderAddress = ReadSenderAddress(item),
                ReceivedAt = received,
                ConversationId = SafeString(() => (string)item.ConversationID),
            };

            dynamic? parent = null;
            try
            {
                parent = item.Parent;
                mail.StoreId = SafeString(() => (string)parent.StoreID);
                mail.FolderId = SafeString(() => (string)parent.EntryID);
                mail.InternetMessageId = ReadMapiString(item, "0x1035001F");
                if (mail.InternetMessageId.Length == 0) mail.InternetMessageId = ReadMapiString(item, "0x1035001E");
                try { mail.SentAt = (DateTime)item.SentOn; } catch (COMException) { }
                if (strict && (mail.StoreId.Length == 0 || mail.FolderId.Length == 0 || mail.ConversationId.Length == 0))
                    mail.ReadErrors.Add("格納先または会話IDを取得できません。");
            }
            catch (COMException ex) { if (strict) mail.ReadErrors.Add(ex.Message); }
            finally { Release(parent); }

            dynamic? atts = null;
            try
            {
                atts = item.Attachments;
                int count = atts.Count;
                for (var i = 1; i <= count; i++)
                {
                    dynamic? att = null;
                    try
                    {
                        att = atts[i];
                        if ((int)att.Type != OlByValue)
                        {
                            continue;
                        }

                        var name = (string)att.FileName;
                        if (IsInlineImage(att, name))
                        {
                            continue;
                        }

                        long size = 0;
                        try
                        {
                            size = (int)att.Size;
                        }
                        catch (COMException ex)
                        {
                            if (strict) mail.ReadErrors.Add("添付サイズ: " + ex.Message);
                        }

                        mail.Attachments.Add(new InboundAttachment { Index = i, FileName = name, Size = size });
                    }
                    catch (COMException ex)
                    {
                        if (strict) mail.ReadErrors.Add("添付情報: " + ex.Message);
                    }
                    finally
                    {
                        Release(att);
                    }
                }
            }
            catch (COMException ex)
            {
                if (strict) mail.ReadErrors.Add("添付一覧: " + ex.Message);
            }
            finally
            {
                Release(atts);
            }

            return mail;
        }

        // 差出人のSMTPアドレス。Exchangeの内部アドレス形式のときは、プロパティから取り直す。
        private static string ReadSenderAddress(dynamic item)
        {
            try
            {
                var smtp = ReadMapiString(item, "0x5D01001F");
                if (!string.IsNullOrEmpty(smtp))
                {
                    return smtp;
                }
            }
            catch (COMException)
            {
            }

            return SafeString(() => (string)item.SenderEmailAddress);
        }

        private static bool IsInlineImage(dynamic att, string name)
        {
            if (InlineImageName.IsMatch(name))
            {
                return true;
            }

            if (!ImageExtension.IsMatch(name))
            {
                return false;
            }

            try
            {
                // 本文から参照されている画像には、Content-ID が付いている。
                var cid = ReadMapiString(att, "0x3712001F");
                return !string.IsNullOrEmpty(cid);
            }
            catch (COMException)
            {
                return false;
            }
        }

        private static string SafeString(Func<string> get)
        {
            try
            {
                return get() ?? "";
            }
            catch (COMException)
            {
                return "";
            }
        }

        private static void Release(object? com)
        {
            if (com != null && Marshal.IsComObject(com))
            {
                try
                {
                    Marshal.ReleaseComObject(com);
                }
                catch (ArgumentException)
                {
                }
            }
        }
    }
}
