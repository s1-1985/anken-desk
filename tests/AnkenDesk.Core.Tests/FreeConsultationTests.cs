using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>自由相談の保存と、後からの案件への紐付け（DECISIONS 22）。</summary>
    public sealed class FreeConsultationTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.FromHours(9));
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
                Project = Db.AddSalesProject("ダミー自由相談の紐付け先", "技術", "", Now);
            }
            public ManualAiExchange Exchange(string question = "ダミーの自由な質問") => new ManualAiExchange(question, "ダミー参考情報", Now);
            public FreeConsultationRecord Save(ManualAiExchange exchange, string response = "ダミー回答") =>
                Store.SaveFreeConsultation(exchange, response, true, Now.AddMinutes(5));
            public string Json(Guid id) => Path.Combine(Store.Root, "自由相談記録", id.ToString("N") + ".json");
            public void Dispose() { Db.Dispose(); Temp.Dispose(); }
        }

        [Fact]
        public void Saved_free_consultation_roundtrips_and_is_not_attached_to_any_project()
        {
            using (var f = new Fixture())
            {
                var exchange = f.Exchange(); f.Save(exchange);
                var store = new LocalDocumentStore(f.Store.Root);
                var item = store.ListFreeConsultations().Single();
                Assert.False(item.IsLinked);
                Assert.Equal(exchange.Question, item.Record.Question); Assert.Equal("ダミー回答", item.Record.Response);
                Assert.Equal(exchange.Preview, item.Record.CopyPreview);
                Assert.Contains("自由相談（案件未指定）", item.Record.Transcript());
                Assert.Equal(item.Record.RequestId, store.ReadFreeConsultation(exchange.RequestId.ToString("N")).RequestId);
                Assert.Empty(store.ListProjectConsultations(f.Project.Id));
                Assert.False(Directory.Exists(Path.Combine(f.Store.Root, "相談記録")));
            }
        }

        [Fact]
        public void Unconfirmed_empty_and_rewritten_answers_are_rejected()
        {
            using (var f = new Fixture())
            {
                Assert.Throws<InvalidOperationException>(() => f.Store.SaveFreeConsultation(f.Exchange(), "回答", false, Now.AddMinutes(1)));
                Assert.Throws<ArgumentException>(() => f.Save(f.Exchange(), "  "));
                Assert.Throws<InvalidDataException>(() => f.Store.SaveFreeConsultation(f.Exchange(), "回答", true, Now.AddSeconds(-1)));
                Assert.Empty(f.Store.ListFreeConsultations());

                var exchange = f.Exchange(); f.Save(exchange); var bytes = File.ReadAllBytes(f.Json(exchange.RequestId));
                Assert.Throws<InvalidOperationException>(() => f.Save(exchange, "書き換えた回答"));
                var again = f.Store.SaveFreeConsultation(exchange, "ダミー回答", true, Now.AddDays(1));
                Assert.Equal(Now.AddMinutes(5).ToString("O"), again.RecordedAt);
                Assert.Equal(bytes, File.ReadAllBytes(f.Json(exchange.RequestId)));
                Assert.Single(f.Store.ListFreeConsultations());
            }
        }

        [Fact]
        public void Linking_creates_the_project_record_with_the_same_content_and_keeps_the_free_record()
        {
            using (var f = new Fixture())
            {
                var exchange = f.Exchange(); var free = f.Save(exchange); var bytes = File.ReadAllBytes(f.Json(exchange.RequestId));
                Assert.Throws<InvalidOperationException>(() => f.Store.LinkFreeConsultation(free.RequestId, f.Project, false));
                Assert.Empty(f.Store.ListProjectConsultations(f.Project.Id));

                var result = f.Store.LinkFreeConsultation(free.RequestId, f.Project, true);
                Assert.Empty(result.ViewError);
                var record = f.Store.ListProjectConsultations(f.Project.Id).Single();
                Assert.Equal(free.RequestId, record.RequestId); Assert.Equal(free.Question, record.Question);
                Assert.Equal(free.Context, record.Context); Assert.Equal(free.Response, record.Response);
                Assert.Equal(free.CreatedAt, record.CreatedAt); Assert.Equal(free.RecordedAt, record.RecordedAt);
                Assert.Equal(f.Project.Name, record.ProjectName);

                var item = f.Store.ListFreeConsultations().Single();
                Assert.True(item.IsLinked); Assert.Equal(f.Project.Id.ToString("N"), item.LinkedProjectId); Assert.Equal(f.Project.Name, item.LinkedProjectName);
                Assert.Equal(bytes, File.ReadAllBytes(f.Json(exchange.RequestId)));
            }
        }

        [Fact]
        public void A_free_consultation_links_to_one_project_only_and_project_saved_ids_cannot_become_free()
        {
            using (var f = new Fixture())
            {
                var free = f.Save(f.Exchange());
                f.Store.LinkFreeConsultation(free.RequestId, f.Project, true);
                var other = f.Db.AddSalesProject("別のダミー案件", "", "", Now);
                Assert.Throws<InvalidOperationException>(() => f.Store.LinkFreeConsultation(free.RequestId, other, true));
                Assert.Throws<InvalidOperationException>(() => f.Store.LinkFreeConsultation(free.RequestId, f.Project, true));
                Assert.Empty(f.Store.ListProjectConsultations(other.Id));
                Assert.Throws<InvalidOperationException>(() => f.Store.LinkFreeConsultation(Guid.NewGuid().ToString("N"), f.Project, true));
                Assert.Throws<InvalidDataException>(() => f.Store.LinkFreeConsultation("../x", f.Project, true));

                var projectOnly = f.Exchange("案件の画面から保存した質問");
                f.Store.SaveProjectConsultation(f.Project, projectOnly, "回答", true, Now.AddMinutes(1));
                Assert.Throws<InvalidOperationException>(() => f.Save(projectOnly, "回答"));
                Assert.Single(f.Store.ListFreeConsultations());
            }
        }

        [Fact]
        public void Tampered_free_record_is_rejected_and_backup_validation_checks_free_records()
        {
            using (var f = new Fixture())
            {
                var exchange = f.Exchange(); var record = f.Save(exchange);
                var backup = Path.Combine(f.Temp.Path, "backups"); var restore = Path.Combine(f.Temp.Path, "restores");
                Directory.CreateDirectory(backup); Directory.CreateDirectory(restore);
                var package = WorkspaceBackup.Create(f.DbPath, f.Workspace, Path.Combine(f.Temp.Path, "mail-stage"), backup, Now);
                var restored = WorkspaceBackup.Restore(package, restore, "restored");
                Assert.Equal(record.RequestId, new LocalDocumentStore(Path.Combine(restored.Workspace, "_案件デスク資料")).ListFreeConsultations().Single().Record.RequestId);

                record.CopyPreview = "異なる相談文";
                using (var output = File.Create(f.Json(exchange.RequestId))) new DataContractJsonSerializer(typeof(FreeConsultationRecord)).WriteObject(output, record);
                Assert.Throws<InvalidDataException>(() => f.Store.ListFreeConsultations());
                var backup2 = Path.Combine(f.Temp.Path, "backups2"); Directory.CreateDirectory(backup2);
                Assert.Throws<InvalidDataException>(() => WorkspaceBackup.Create(f.DbPath, f.Workspace, Path.Combine(f.Temp.Path, "mail-stage"), backup2, Now));
            }
        }
    }
}
