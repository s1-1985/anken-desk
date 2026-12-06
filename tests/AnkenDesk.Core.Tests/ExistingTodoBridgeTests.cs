using System;
using System.Globalization;
using System.IO;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    public sealed class ExistingTodoBridgeTests
    {
        private const string Url = "https://todo.example.invalid/";
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 6, 6, 0, 0, TimeSpan.FromHours(9));
        [Theory]
        [InlineData("https://todo.example.invalid", Url)]
        [InlineData(" https://todo.example.invalid/ ", Url)]
        [InlineData("https://todo.example.invalid/app/index.html", "https://todo.example.invalid/app/index.html")]
        public void Existing_https_app_url_is_validated_without_sending_requests(string input, string expected)
        { Assert.Equal(expected, ExistingTodoBridge.ValidateUrl(input)); }

        [Theory]
        [InlineData("")]
        [InlineData("http://todo.example.invalid/")]
        [InlineData("javascript:alert(1)")]
        [InlineData("file:///C:/dummy.txt")]
        [InlineData("data:text/html,test")]
        [InlineData("https://user:pass@todo.example.invalid/")]
        [InlineData("https://todo.example.invalid/?token=dummy")]
        [InlineData("https://todo.example.invalid/#task=dummy")]
        [InlineData("https://todo.example.invalid:8443/")]
        [InlineData("https://localhost/")]
        [InlineData("https://127.0.0.1/")]
        [InlineData("https://[::1]/")]
        [InlineData("https://todo.example.invalid./")]
        [InlineData("https://todo.example.invalid/\r\nother")]
        [InlineData("https://todo.example.invalid/\\evil")]
        public void Unsafe_or_non_application_urls_are_rejected(string input)
        { Assert.Throws<ArgumentException>(() => ExistingTodoBridge.ValidateUrl(input)); }

        [Fact]
        public void Draft_includes_only_explicit_task_fields_and_selected_project_identity()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var project = db.AddSalesProject("ダミー案件", "技術", "自動転記しない内部方針", Now);
                var draft = new TodoTransferDraft(Url, project, "確認の連絡", new DateTime(2026, 12, 7), "本人が転記するメモ\n二行目");
                Assert.Contains(project.Name, draft.Memo); Assert.Contains(draft.SearchKey, draft.Memo); Assert.Equal("2026-12-07", draft.Date);
                Assert.DoesNotContain(project.Purpose, draft.Memo); Assert.DoesNotContain(t.Path, draft.Memo); Assert.DoesNotContain(Url, draft.Memo);
                Assert.Contains("まだ登録していない", draft.Preview); Assert.Equal("確認の連絡", draft.TextForCopy("title", true));
                Assert.Equal(draft.Memo, draft.TextForCopy("memo", true)); Assert.Equal(draft.SearchKey, draft.TextForCopy("key", true));
            }
        }
        [Theory]
        [InlineData("title")]
        [InlineData("date")]
        [InlineData("memo")]
        [InlineData("key")]
        public void Copy_requires_confirmation_for_each_available_field(string field)
        { var draft = new TodoTransferDraft(Url, null, "ダミー作業", Now.Date, "ダミーメモ"); Assert.Throws<InvalidOperationException>(() => draft.TextForCopy(field, false)); }

        [Fact]
        public void Standalone_todo_use_does_not_require_a_project_or_invent_a_search_key()
        {
            var draft = new TodoTransferDraft(Url, null, "個人の作業", Now.Date, "手入力のみ");
            Assert.Equal("手入力のみ", draft.Memo); Assert.Equal("", draft.SearchKey); Assert.Throws<InvalidOperationException>(() => draft.TextForCopy("key", true));
            Assert.Throws<ArgumentException>(() => draft.TextForCopy("unknown", true));
        }
        [Fact]
        public void Project_search_key_is_stable_after_renaming_and_different_for_another_project()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var a = db.AddSalesProject("ダミーA", "技術", "", Now); var b = db.AddSalesProject("ダミーB", "見積", "", Now);
                var key = ExistingTodoBridge.ProjectSearchKey(a.Id); db.UpdateSalesProject(a.Id, a.Revision, "改名後", a.Kind, a.Purpose, false, Now);
                var draft = new TodoTransferDraft(Url, db.GetSalesProject(a.Id), "ダミー", Now.Date, "");
                Assert.Equal(key, draft.SearchKey); Assert.NotEqual(key, ExistingTodoBridge.ProjectSearchKey(b.Id)); Assert.Contains("改名後", draft.Memo);
                Assert.Throws<ArgumentException>(() => ExistingTodoBridge.ProjectSearchKey(Guid.Empty));
            }
        }
        [Fact]
        public void Invalid_or_oversize_inputs_are_not_silently_truncated()
        {
            Assert.Throws<ArgumentException>(() => new TodoTransferDraft(Url, null, " ", Now.Date, ""));
            Assert.Throws<ArgumentException>(() => new TodoTransferDraft(Url, null, "一行\n二行", Now.Date, ""));
            Assert.Throws<ArgumentException>(() => new TodoTransferDraft(Url, null, new string('x', 251), Now.Date, ""));
            Assert.Throws<ArgumentException>(() => new TodoTransferDraft(Url, null, "ダミー", Now.Date, new string('x', 4001)));
            Assert.Throws<ArgumentException>(() => ExistingTodoBridge.ValidateUrl(new string('x', 2049)));
            Assert.Throws<ArgumentException>(() => new TodoTransferDraft(Url, null, "ダミー", Now.Date, "途中\0失われる文字"));
        }
        [Fact]
        public void Date_and_marker_do_not_depend_on_display_culture_or_put_task_content_in_url()
        {
            var saved = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar-SA");
                var draft = new TodoTransferDraft(Url, null, "機密をURLへ入れない", new DateTime(2027, 1, 2), "URLへ付加しないメモ");
                Assert.Equal("2027-01-02", draft.TextForCopy("date", true)); Assert.Equal(Url, draft.Destination);
            }
            finally { CultureInfo.CurrentCulture = saved; }
        }
    }
}
