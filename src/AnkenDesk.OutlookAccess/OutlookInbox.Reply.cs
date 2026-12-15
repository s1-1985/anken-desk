using System;
using System.Runtime.InteropServices;
using AnkenDesk.Core;

namespace AnkenDesk.OutlookAccess
{
    /// <summary>追跡中の会話への返信の下書き（DECISIONS 08）。送信はOutlookの画面で本人がする。</summary>
    public sealed partial class OutlookInbox
    {
        /// <summary>受信トレイを新しい順にたどる上限。これを超えて古い会話には返信の下書きを作らない。</summary>
        public const int ReplyScanLimit = 5000;

        /// <summary>
        /// 会話の中で、相手から届いた一番新しいメール（登録したストアの受信トレイ）に対する返信の下書きを開く。
        /// 送らない。開いたOutlookは、自分で起動したものでも閉じない（下書きを開いたままにするため）。
        /// 見つからなければ null。見つかれば、返信の元にしたメールの件名と受信日時。
        /// </summary>
        public MailReplyOpened? OpenReply(MailWatch watch, bool replyAll)
        {
            if (watch == null) throw new ArgumentNullException(nameof(watch));
            if (string.IsNullOrEmpty(watch.ConversationId)) throw new InvalidOperationException("この会話には会話IDがありません。Outlookで返信してください。");
            dynamic? store = null; dynamic? folder = null; dynamic? items = null; dynamic? target = null;
            try
            {
                store = _ns!.GetStoreFromID(watch.StoreId);
                folder = store.GetDefaultFolder(OlFolderInbox);
                items = folder.Items;
                items.Sort("[ReceivedTime]", true);
                int count = items.Count;
                var since = watch.Since.LocalDateTime;
                for (var i = 1; i <= count && i <= ReplyScanLimit && target == null; i++)
                {
                    dynamic? item = null;
                    try
                    {
                        item = items[i];
                        if ((int)item.Class != OlMailClass) continue;
                        if ((DateTime)item.ReceivedTime < since) break;
                        if (string.Equals((string)item.ConversationID, watch.ConversationId, StringComparison.Ordinal))
                        { target = item; item = null; }
                    }
                    catch (COMException) { } // 読めない1件は飛ばす
                    finally { Release(item); }
                }
                if (target == null) return null;

                // 下書きを開く失敗は、ほかのメールへ移らず、そのまま知らせる。
                var opened = new MailReplyOpened { Subject = (string)target.Subject, ReceivedAt = (DateTime)target.ReceivedTime };
                dynamic? reply = null;
                try
                {
                    reply = replyAll ? target.ReplyAll() : target.Reply();
                    reply.Display();
                    _keepOpen = true;
                }
                finally { Release(reply); }
                return opened;
            }
            catch (COMException ex)
            { throw new InvalidOperationException("Outlookで返信の下書きを開けませんでした: " + ex.Message, ex); }
            finally { Release(target); Release(items); Release(folder); Release(store); }
        }
    }

    /// <summary>返信の下書きを開いた元のメール。</summary>
    public sealed class MailReplyOpened
    {
        public string Subject { get; internal set; } = "";
        public DateTime ReceivedAt { get; internal set; }
    }
}
