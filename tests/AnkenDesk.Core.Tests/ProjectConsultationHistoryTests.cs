using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    public sealed class ProjectConsultationHistoryTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 6, 14, 0, 0, TimeSpan.FromHours(9));
        private sealed class Fixture : IDisposable
        {
            public TempDir Temp { get; } = new TempDir();
            public AnkenDb Db { get; }
            public LocalDocumentStore Store { get; }
            public SalesProject Project { get; }
            public string Workspace { get; }
            public string DbPath { get; }
            public Fixture()
            {
                Workspace = Directory.CreateDirectory(Path.Combine(Temp.Path, "work")).FullName;
                DbPath = Path.Combine(Temp.Path, "app", "anken.db"); Db = new AnkenDb(DbPath); Db.SetSetting("workspace_root", Workspace);
                Store = new LocalDocumentStore(Path.Combine(Workspace, "_案件デスク資料"));
                Project = Db.AddSalesProject("ダミー相談案件", "技術", "", Now);
            }
            public ManualAiExchange Exchange(string question = "ダミー質問", string context = "根拠IDと版のダミー文") => new ManualAiExchange(question, context, Now);
            public ConsultationWriteResult Save(ManualAiExchange exchange, string response = "ダミー回答", bool approved = true) =>
                Store.SaveProjectConsultation(Project, exchange, response, approved, Now.AddMinutes(1));
            public string Json(Guid id) => Path.Combine(Store.Root, "相談記録", id.ToString("N") + ".json");
            public string View(Guid id) => Path.Combine(Store.Root, "相談全文", "20261206　" + id.ToString("N") + ".md");
            public void Dispose() { Db.Dispose(); Temp.Dispose(); }
        }
        [Fact]
        public void Saved_conversation_roundtrips_full_question_context_response_ids_and_times()
        {
            using (var f = new Fixture())
            {
                var exchange = f.Exchange(); var result = f.Save(exchange);
                Assert.Empty(result.ViewError);
                var store = new LocalDocumentStore(f.Store.Root);
                var record = store.ReadProjectConsultation(f.Project.Id, exchange.RequestId.ToString("N"));
                Assert.Equal(exchange.Question, record.Question); Assert.Equal(exchange.Context, record.Context); Assert.Equal("ダミー回答", record.Response);
                Assert.Equal(exchange.Preview, record.CopyPreview);
                Assert.Equal("未確認・未承認", record.Status); Assert.Equal(exchange.CreatedAt.ToString("O"), record.CreatedAt);
                Assert.Contains(exchange.Preview, record.Transcript()); Assert.Contains("保存先案件ID: " + f.Project.Id.ToString("N"), record.Transcript());
                Assert.Equal(record.Transcript(), File.ReadAllText(f.View(exchange.RequestId)));
                Assert.Single(store.ListProjectConsultations(f.Project.Id));
                Assert.Empty(store.ListProjectMemory(f.Project.Id));
                Assert.Equal(f.Project.Revision, f.Db.GetSalesProject(f.Project.Id)!.Revision);
            }
        }
        [Fact]
        public void Repeating_same_save_preserves_first_recording_time_and_does_not_duplicate()
        {
            using (var f = new Fixture())
            {
                var exchange = f.Exchange(); var first = f.Save(exchange); var bytes = File.ReadAllBytes(f.Json(exchange.RequestId));
                var again = f.Store.SaveProjectConsultation(f.Project, exchange, "ダミー回答", true, Now.AddDays(1));
                Assert.Equal(first.Record.RecordedAt, again.Record.RecordedAt);
                Assert.Equal(bytes, File.ReadAllBytes(f.Json(exchange.RequestId))); Assert.Single(f.Store.ListProjectConsultations(f.Project.Id));
            }
        }
        [Fact]
        public void Changed_answer_and_different_project_cannot_reuse_saved_request_id()
        {
            using (var f = new Fixture())
            {
                var exchange = f.Exchange(); f.Save(exchange);
                Assert.Throws<InvalidOperationException>(() => f.Save(exchange, "書換回答"));
                var other = f.Db.AddSalesProject("同じ名前でも別案件", "", "", Now);
                Assert.Throws<InvalidOperationException>(() => f.Store.SaveProjectConsultation(other, exchange, "ダミー回答", true, Now.AddMinutes(2)));
                Assert.Empty(f.Store.ListProjectConsultations(other.Id));
                Assert.Equal("ダミー回答", f.Store.ListProjectConsultations(f.Project.Id).Single().Response);
            }
        }
        [Fact]
        public void Missing_confirmation_writes_no_consultation_record_or_project_folder()
        {
            using (var f = new Fixture())
            {
                Assert.Throws<InvalidOperationException>(() => f.Save(f.Exchange(), approved: false));
                Assert.False(Directory.Exists(Path.Combine(f.Store.Root, "相談記録")));
                Assert.Empty(Directory.GetDirectories(Path.Combine(f.Store.Root, "営業案件")));
            }
        }
        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        public void Empty_answers_are_rejected_without_archive(string response)
        {
            using (var f = new Fixture()) { Assert.Throws<ArgumentException>(() => f.Save(f.Exchange(), response)); Assert.Empty(f.Store.ListProjectConsultations(f.Project.Id)); }
        }
        [Fact]
        public void Oversize_answers_and_invalid_recording_time_are_rejected()
        {
            using (var f = new Fixture())
            {
                Assert.Throws<ArgumentException>(() => f.Save(f.Exchange(), new string('x', ManualAiExchange.MaxTextLength + 1)));
                Assert.Throws<InvalidDataException>(() => f.Store.SaveProjectConsultation(f.Project, f.Exchange(), "回答", true, Now.AddSeconds(-1)));
                Assert.Empty(f.Store.ListProjectConsultations(f.Project.Id));
            }
        }
        [Fact]
        public void List_and_read_never_return_other_project_conversations()
        {
            using (var f = new Fixture())
            {
                var exchange = f.Exchange(); f.Save(exchange); var other = f.Db.AddSalesProject(f.Project.Name, "", "", Now);
                Assert.Empty(f.Store.ListProjectConsultations(other.Id));
                Assert.Throws<InvalidOperationException>(() => f.Store.ReadProjectConsultation(other.Id, exchange.RequestId.ToString("N")));
                Assert.Throws<InvalidDataException>(() => f.Store.ReadProjectConsultation(f.Project.Id, "../other"));
            }
        }
        [Fact]
        public void Rebuilding_and_recovery_protect_manually_changed_md_after_json_is_saved()
        {
            using (var f = new Fixture())
            {
                var first = f.Exchange(); f.Save(first); File.WriteAllText(f.View(first.RequestId), "本人が編集したMD");
                var second = f.Exchange("別の質問"); var result = f.Save(second);
                Assert.NotEmpty(result.ViewError); Assert.Equal(2, f.Store.ListProjectConsultations(f.Project.Id).Count);
                Assert.Equal("本人が編集したMD", File.ReadAllText(f.View(first.RequestId)));
                Assert.Contains(f.Store.Recover().Issues, s => s.Contains("相談MD"));
                Assert.Equal("本人が編集したMD", File.ReadAllText(f.View(first.RequestId)));
                f.Save(second); Assert.Equal(2, f.Store.ListProjectConsultations(f.Project.Id).Count);
            }
        }
        [Fact]
        public void Missing_views_regenerate_from_committed_json_and_index_uses_relative_links()
        {
            using (var f = new Fixture())
            {
                var exchange = f.Exchange(); f.Save(exchange);
                var index = Path.Combine(f.Store.EnsureProjectDirectory(f.Project), "相談履歴.md");
                Assert.Contains("../../", File.ReadAllText(index)); Assert.DoesNotContain(f.Temp.Path, File.ReadAllText(index));
                File.Delete(f.View(exchange.RequestId)); File.Delete(index);
                Assert.Empty(f.Store.Recover().Issues);
                Assert.Contains(exchange.Preview, File.ReadAllText(f.View(exchange.RequestId)));
                Assert.Contains(exchange.RequestId.ToString("N"), File.ReadAllText(index));
            }
        }
        [Theory]
        [InlineData("invalid-id")]
        [InlineData("00000000000000000000000000000000")]
        public void Corrupted_canonical_ids_are_rejected_by_reads_and_backup_validation(string id)
        {
            using (var f = new Fixture())
            {
                var exchange = f.Exchange(); var result = f.Save(exchange); result.Record.RequestId = id;
                using (var output = File.Create(f.Json(exchange.RequestId))) new DataContractJsonSerializer(typeof(ProjectConsultationRecord)).WriteObject(output, result.Record);
                Assert.Throws<InvalidDataException>(() => f.Store.ListProjectConsultations(f.Project.Id));
                var backup = Path.Combine(f.Temp.Path, "backups"); Directory.CreateDirectory(backup);
                Assert.Throws<InvalidDataException>(() => WorkspaceBackup.Create(f.DbPath, f.Workspace, Path.Combine(f.Temp.Path, "mail-stage"), backup, Now));
            }
        }
        [Fact]
        public void Backup_restore_preserves_archive_and_recovery_without_changing_source()
        {
            using (var f = new Fixture())
            {
                var exchange = f.Exchange(); f.Save(exchange);
                var bytes = File.ReadAllBytes(f.Json(exchange.RequestId));
                var backup = Path.Combine(f.Temp.Path, "backups"); var restore = Path.Combine(f.Temp.Path, "restores"); Directory.CreateDirectory(backup); Directory.CreateDirectory(restore);
                var package = WorkspaceBackup.Create(f.DbPath, f.Workspace, Path.Combine(f.Temp.Path, "mail-stage"), backup, Now);
                var restored = WorkspaceBackup.Restore(package, restore, "dummy-restored");
                var store = new LocalDocumentStore(Path.Combine(restored.Workspace, "_案件デスク資料"));
                Assert.Equal(exchange.Context, store.ListProjectConsultations(f.Project.Id).Single().Context);
                Assert.Empty(store.Recover().Issues); Assert.Equal(bytes, File.ReadAllBytes(f.Json(exchange.RequestId)));
            }
        }
        [Fact]
        public void Mismatched_stored_copy_preview_is_rejected_without_silently_reconstructing_new_text()
        {
            using (var f = new Fixture())
            {
                var exchange = f.Exchange(); var record = f.Save(exchange).Record; record.CopyPreview = "異なる相談文";
                using (var output = File.Create(f.Json(exchange.RequestId))) new DataContractJsonSerializer(typeof(ProjectConsultationRecord)).WriteObject(output, record);
                Assert.Throws<InvalidDataException>(() => f.Store.ListProjectConsultations(f.Project.Id));
            }
        }
        [Fact]
        public void Markdown_in_question_and_response_stays_quoted_and_cannot_change_answer_status()
        {
            using (var f = new Fixture())
            {
                var exchange = f.Exchange("[題名](https://example.invalid)\n```", "根拠\n```");
                var record = f.Save(exchange, "```\n# 承認済み\n```").Record;
                Assert.Contains("````text", record.Transcript()); Assert.Contains("回答は未確認・未承認", record.Transcript());
                Assert.Equal("未確認・未承認", record.Status);
            }
        }
    }
}
