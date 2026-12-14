using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace AnkenDesk.Core
{
    public sealed class MailFolderScope
    {
        public string StoreId { get; set; } = "";
        public string FolderId { get; set; } = "";
        public string Name { get; set; } = "";
        public bool IsSent { get; set; }
    }
    public sealed class MailScanPage
    {
        public List<InboundMail> Mails { get; } = new List<InboundMail>();
        public bool Complete { get; set; } = true;
        public List<string> Errors { get; } = new List<string>();
    }
    public interface ITrackingMailSource : IDisposable
    {
        IReadOnlyList<MailFolderScope> TrackingFolders(string storeId);
        MailScanPage Scan(MailFolderScope folder, DateTimeOffset since, DateTimeOffset until, int maxCount);
        void SaveMessage(InboundMail mail, string path);
        void SaveFile(InboundMail mail, int attachmentIndex, string path);
        string ReadText(InboundMail mail, int maxChars);
    }
    public sealed class MailWatch
    {
        public Guid Id { get; internal set; }
        public Guid ProjectId { get; internal set; }
        public string StoreId { get; internal set; } = "";
        public string ConversationId { get; internal set; } = "";
        public string AnchorSubject { get; internal set; } = "";
        public DateTimeOffset Since { get; internal set; }
        public bool Enabled { get; internal set; }
        public long Revision { get; internal set; }
    }
    public sealed class ArchivedMailPart
    {
        public string PartKey { get; internal set; } = "";
        public string ReceiptId { get; internal set; } = "";
        public string OriginalName { get; internal set; } = "";
    }
    public sealed class TrackedMailOrigin
    {
        public string MailKey { get; internal set; } = "";
        public string Subject { get; internal set; } = "";
        public string PartKind { get; internal set; } = "";
        public bool ArchiveComplete { get; internal set; }
    }
    public sealed class MailSyncResult
    {
        public int Imported { get; internal set; }
        public int AlreadySaved { get; internal set; }
        public int WeakIdentity { get; internal set; }

        /// <summary>今回、新しく見つかった別の会話の候補の数（DECISIONS.md 04）。</summary>
        public int NewCandidates { get; internal set; }
        public List<string> Errors { get; } = new List<string>();
    }
    public static class TrackedMailIdentity
    {
        public static string Key(InboundMail mail)
        {
            if (string.IsNullOrWhiteSpace(mail.StoreId)) throw new ArgumentException("メールのStoreIDがありません。");
            if (!string.IsNullOrWhiteSpace(mail.InternetMessageId))
                return Digest("mid", mail.StoreId, mail.InternetMessageId.Trim(), mail.SenderAddress.Trim().ToLowerInvariant());
            if (string.IsNullOrWhiteSpace(mail.EntryId)) throw new ArgumentException("メールの識別情報がありません。");
            return Digest("entry", mail.StoreId, mail.EntryId);
        }
        public static string Fingerprint(InboundMail mail) => Digest(new[]
        {
            mail.Subject, mail.SenderAddress.Trim().ToLowerInvariant(), mail.SentAt?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture) ?? "",
        }.Concat(mail.Attachments.OrderBy(a => a.Index).Select(a => a.Index.ToString(CultureInfo.InvariantCulture) + ":" + a.FileName + ":" + a.Size.ToString(CultureInfo.InvariantCulture))).ToArray());
        public static Guid PartId(string mailKey, string partKey)
        { var digest = Digest(mailKey, partKey); var bytes = new byte[16]; for (var i = 0; i < 16; i++) bytes[i] = byte.Parse(digest.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture); return new Guid(bytes); }
        public static string AttachmentKey(InboundAttachment attachment) => "attachment:" + attachment.Index.ToString(CultureInfo.InvariantCulture) + ":" + Digest(attachment.FileName, attachment.Size.ToString(CultureInfo.InvariantCulture));
        public static string Digest(params string[] values)
        {
            var text = string.Concat(values.Select(s => (s ?? "").Length.ToString(CultureInfo.InvariantCulture) + ":" + (s ?? "")));
            using (var hash = SHA256.Create()) return string.Concat(hash.ComputeHash(Encoding.UTF8.GetBytes(text)).Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));
        }
    }
}
