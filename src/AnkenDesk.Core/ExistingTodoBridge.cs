using System;
using System.Globalization;
using System.Linq;

namespace AnkenDesk.Core
{
    /// <summary>既存Web ToDoへの利用者操作による連携。通信・認証・タスク保存は実施しない。</summary>
    public static class ExistingTodoBridge
    {
        public static string ValidateUrl(string value)
        {
            if (value == null || value.Length > 2048) throw new ArgumentException("普段使っているToDoのHTTPS URLを入力してください。");
            value = value.Trim();
            if (value.Length == 0 || value.Any(char.IsControl) || value.IndexOfAny(new[] { '\\', '"', '<', '>' }) >= 0
                || !Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort
                || uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0 || uri.HostNameType != UriHostNameType.Dns
                || uri.Host.IndexOf('.') < 0 || uri.Host.EndsWith(".", StringComparison.Ordinal) || uri.IsLoopback)
                throw new ArgumentException("HTTPSのアプリURLを指定してください。認証情報・クエリ・画面内リンク・特殊ポートは指定できません。");
            return uri.AbsoluteUri;
        }
        public static string ProjectSearchKey(Guid projectId)
        {
            if (projectId == Guid.Empty) throw new ArgumentException("営業案件IDが空です。");
            return "[案件デスク:" + projectId.ToString("N") + "]";
        }
    }
    public sealed class TodoTransferDraft
    {
        public string Destination { get; }
        public string Title { get; }
        public string Date { get; }
        public string Memo { get; }
        public string SearchKey { get; }
        public string Preview { get; }
        public TodoTransferDraft(string destination, SalesProject? project, string title, DateTime date, string notes)
        {
            Destination = ExistingTodoBridge.ValidateUrl(destination);
            if (string.IsNullOrWhiteSpace(title) || title.Length > 250 || title.Any(char.IsControl)) throw new ArgumentException("件名を改行なし・250文字以内で入力してください。");
            if (notes == null || notes.Length > 4000 || notes.Any(c => char.IsControl(c) && c != '\n' && c != '\r' && c != '\t')) throw new ArgumentException("メモは4000文字以内で入力してください。");
            Title = title.Trim(); Date = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            SearchKey = project == null ? "" : ExistingTodoBridge.ProjectSearchKey(project.Id);
            Memo = project == null ? notes : SearchKey + "\n案件: " + project.Name + "\n種別: " + project.Kind + "\n\n" + notes;
            Preview = "転記先: " + Destination + "\n件名: " + Title + "\n日付: " + Date + "\n\nメモ全文:\n" + Memo
                + "\n\nこれは転記用の下書き。ToDoへはまだ登録していない。日付や重要・ラベルはToDo画面で確認して保存する。";
        }
        public string TextForCopy(string field, bool approved)
        {
            if (!approved) throw new InvalidOperationException("転記先とコピー対象の全文を確認してください。");
            switch (field)
            {
                case "title": return Title;
                case "date": return Date;
                case "memo": return Memo;
                case "key": if (SearchKey.Length > 0) return SearchKey; throw new InvalidOperationException("検索キーを作る営業案件を選んでください。");
                default: throw new ArgumentException("コピー対象が不正です。");
            }
        }
    }
}
