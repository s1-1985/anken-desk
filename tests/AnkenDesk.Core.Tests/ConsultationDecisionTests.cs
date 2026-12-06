using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    public sealed class ConsultationDecisionTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 6, 16, 0, 0, TimeSpan.FromHours(9));
        private sealed class Fixture : IDisposable
        {
            public TempDir Temp { get; } = new TempDir();
            public AnkenDb Db { get; }
            public LocalDocumentStore Store { get; }
            public SalesProject Project { get; }
            public ManualAiExchange Exchange { get; }
            public string Workspace { get; }
            public string DbPath { get; }
            public string RequestId => Exchange.RequestId.ToString("N");
            public Fixture()
            {
                Workspace = Directory.CreateDirectory(Path.Combine(Temp.Path, "work")).FullName;
                DbPath = Path.Combine(Temp.Path, "app", "anken.db"); Db = new AnkenDb(DbPath); Db.SetSetting("workspace_root", Workspace);
                Store = new LocalDocumentStore(Path.Combine(Workspace, "_案件デスク資料")); Project = Db.AddSalesProject("ダミー判断案件", "技術", "", Now);
                Exchange = new ManualAiExchange("ダミー質問", "ダミー根拠ID・版", Now);
                Store.SaveProjectConsultation(Project, Exchange, "ダミーAI提案", true, Now);
            }
            public ConsultationDecisionSnapshot Read() => Store.ReadConsultationDecision(Project.Id, RequestId);
            public ConsultationDecisionWriteResult Save(string state = "採用", string scope = "回答の案Aのみ", string reason = "ダミー根拠と照合したため",
                long revision = 0, Guid? eventId = null, bool confirmed = true) => Store.SaveConsultationDecision(Project.Id, RequestId,
                    Read().ConsultationHash, eventId ?? Guid.NewGuid(), revision, state, scope, reason, confirmed, Now.AddMinutes(1 + revision));
            public string SourcePath => Path.Combine(Store.Root, "相談記録", RequestId + ".json");
            public string ViewPath => Path.Combine(Store.Root, "相談判断表示", "20261206　" + RequestId + ".md");
            public string EventPath(ConsultationDecision entry) => Path.Combine(Store.Root, "相談判断", RequestId, entry.Revision.ToString("D4") + "_" + entry.EventId + ".json");
            public void Dispose() { Db.Dispose(); Temp.Dispose(); }
        }
        [Fact]
        public void No_decision_defaults_to_unrecorded_without_creating_decision_files()
        {
            using (var f = new Fixture()) { Assert.Null(f.Read().Current); Assert.Empty(f.Read().History); Assert.False(Directory.Exists(Path.Combine(f.Store.Root, "相談判断"))); }
        }
        [Theory]
        [InlineData("採用")]
        [InlineData("一部採用")]
        [InlineData("見送り")]
        [InlineData("保留")]
        public void Decisions_roundtrip_scope_reason_and_exact_source_without_promoting_answer_or_memory(string state)
        {
            using (var f = new Fixture())
            {
                var source = File.ReadAllBytes(f.SourcePath);
                var originalMd = Path.Combine(f.Store.Root, "相談全文", "20261206　" + f.RequestId + ".md"); var md = File.ReadAllBytes(originalMd);
                var result = f.Save(state); Assert.Empty(result.ViewError); var read = f.Read();
                Assert.Equal(state, read.Current!.State); Assert.Equal("回答の案Aのみ", read.Current.Scope);
                Assert.Equal("ダミー根拠と照合したため", read.Current.Reason); Assert.True(read.Current.UserConfirmed);
                Assert.Equal(read.ConsultationHash, read.Current.ConsultationHash); Assert.Equal(1, read.Current.Revision);
                Assert.Equal(source, File.ReadAllBytes(f.SourcePath)); Assert.Equal(md, File.ReadAllBytes(originalMd));
                Assert.Equal("未確認・未承認", f.Store.ReadProjectConsultation(f.Project.Id, f.RequestId).Status);
                Assert.Empty(f.Store.ListProjectMemory(f.Project.Id)); Assert.Equal(f.Project.Revision, f.Db.GetSalesProject(f.Project.Id)!.Revision);
                Assert.Contains("事実確認", File.ReadAllText(Path.Combine(f.Store.EnsureProjectDirectory(f.Project), "相談判断.md")));
            }
        }
        [Fact]
        public void Changed_decision_and_withdrawal_append_without_erasing_previous_reason()
        {
            using (var f = new Fixture())
            {
                f.Save("一部採用"); f.Save("見送り", reason: "ダミー追加根拠で変更", revision: 1); f.Save("撤回", reason: "前判断を撤回", revision: 2);
                var history = f.Read().History; Assert.Equal(new[] { "一部採用", "見送り", "撤回" }, history.Select(e => e.State));
                Assert.Equal("ダミー根拠と照合したため", history[0].Reason); Assert.Equal("撤回", f.Read().Current!.State);
                Assert.Equal(new long[] { 1, 2, 3 }, history.Select(e => e.Revision));
            }
        }
        [Fact]
        public void Withdraw_requires_an_existing_decision_and_confirmation_is_mandatory()
        {
            using (var f = new Fixture())
            {
                Assert.Throws<InvalidOperationException>(() => f.Save("撤回"));
                Assert.Throws<InvalidOperationException>(() => f.Save(confirmed: false));
                Assert.Empty(f.Read().History);
            }
        }
        [Theory]
        [InlineData("不明", "対象", "理由")]
        [InlineData("採用", "", "理由")]
        [InlineData("採用", "対象", " ")]
        public void Unknown_states_and_missing_scope_or_reason_fail_without_events(string state, string scope, string reason)
        {
            using (var f = new Fixture()) { Assert.Throws<InvalidDataException>(() => f.Save(state, scope, reason)); Assert.Empty(f.Read().History); }
        }
        [Fact]
        public void Oversize_text_and_stale_revisions_do_not_overwrite_current_decision()
        {
            using (var f = new Fixture())
            {
                Assert.Throws<InvalidDataException>(() => f.Save(scope: new string('x', 4001)));
                Assert.Throws<InvalidDataException>(() => f.Save(reason: new string('x', 2001)));
                f.Save(); Assert.Throws<InvalidOperationException>(() => f.Save("見送り", revision: 0)); Assert.Single(f.Read().History);
            }
        }
        [Fact]
        public void Repeating_saved_event_is_idempotent_even_after_later_revision_but_modified_payload_is_rejected()
        {
            using (var f = new Fixture())
            {
                var id = Guid.NewGuid(); var first = f.Save(eventId: id).Entry; var bytes = File.ReadAllBytes(f.EventPath(first));
                f.Save("見送り", reason: "ダミー追加根拠", revision: 1);
                Assert.Equal(first.RecordedAt, f.Save(eventId: id).Entry.RecordedAt);
                Assert.Equal(bytes, File.ReadAllBytes(f.EventPath(first))); Assert.Equal(2, f.Read().History.Count);
                Assert.Equal("見送り", f.Read().Current!.State);
                Assert.Throws<InvalidOperationException>(() => f.Save(reason: "変更理由", eventId: id));
            }
        }
        [Fact]
        public void Foreign_project_and_changed_source_hash_are_rejected()
        {
            using (var f = new Fixture())
            {
                var other = f.Db.AddSalesProject(f.Project.Name, "", "", Now);
                Assert.Throws<InvalidOperationException>(() => f.Store.ReadConsultationDecision(other.Id, f.RequestId));
                Assert.Throws<InvalidOperationException>(() => f.Store.SaveConsultationDecision(f.Project.Id, f.RequestId, new string('0', 64), Guid.NewGuid(), 0,
                    "採用", "対象", "理由", true, Now)); Assert.Empty(f.Read().History);
            }
        }
        [Fact]
        public void Editing_the_source_after_decision_invalidates_existing_decision_binding()
        {
            using (var f = new Fixture())
            {
                f.Save(); var source = f.Store.ReadProjectConsultation(f.Project.Id, f.RequestId); source.Response = "後から書き換えた回答";
                using (var stream = File.Create(f.SourcePath)) new DataContractJsonSerializer(typeof(ProjectConsultationRecord)).WriteObject(stream, source);
                Assert.Throws<InvalidDataException>(() => f.Read()); Assert.Contains(f.Store.Recover().Issues, x => x.Contains("相談判断"));
            }
        }
        [Fact]
        public void Manual_md_is_protected_after_json_commit_and_retry_does_not_duplicate()
        {
            using (var f = new Fixture())
            {
                f.Save(); File.WriteAllText(f.ViewPath, "本人編集MD"); var id = Guid.NewGuid();
                var result = f.Save("見送り", reason: "訂正", revision: 1, eventId: id); Assert.NotEmpty(result.ViewError);
                Assert.Equal(2, f.Read().History.Count); Assert.Equal("本人編集MD", File.ReadAllText(f.ViewPath));
                f.Save("見送り", reason: "訂正", revision: 1, eventId: id); Assert.Equal(2, f.Read().History.Count);
                Assert.Contains(f.Store.Recover().Issues, x => x.Contains("相談判断MD"));
            }
        }
        [Fact]
        public void Missing_views_recover_and_backup_restore_preserves_source_and_decision_history()
        {
            using (var f = new Fixture())
            {
                f.Save(); File.Delete(f.ViewPath); Assert.Empty(f.Store.Recover().Issues); Assert.True(File.Exists(f.ViewPath));
                var backups = Path.Combine(f.Temp.Path, "backups"); var restores = Path.Combine(f.Temp.Path, "restores"); Directory.CreateDirectory(backups); Directory.CreateDirectory(restores);
                var package = WorkspaceBackup.Create(f.DbPath, f.Workspace, Path.Combine(f.Temp.Path, "stage"), backups, Now);
                var restored = WorkspaceBackup.Restore(package, restores, "copy"); var store = new LocalDocumentStore(Path.Combine(restored.Workspace, "_案件デスク資料"));
                Assert.Equal("採用", store.ReadConsultationDecision(f.Project.Id, f.RequestId).Current!.State);
                Assert.Empty(store.Recover().Issues); Assert.Single(f.Read().History);
            }
        }
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Corrupt_event_revision_or_missing_consultation_fails_backup(bool corruptRevision)
        {
            using (var f = new Fixture())
            {
                var entry = f.Save().Entry;
                if (corruptRevision)
                {
                    entry.Revision = 2;
                    using (var stream = File.Create(f.EventPath(f.Read().Current!))) new DataContractJsonSerializer(typeof(ConsultationDecision)).WriteObject(stream, entry);
                }
                else File.Delete(f.SourcePath);
                var backups = Path.Combine(f.Temp.Path, "backups"); Directory.CreateDirectory(backups);
                Assert.Throws<InvalidDataException>(() => WorkspaceBackup.Create(f.DbPath, f.Workspace, Path.Combine(f.Temp.Path, "stage"), backups, Now));
            }
        }
        [Fact]
        public void Dates_and_markdown_cannot_reorder_history_or_execute_as_approved_instructions()
        {
            using (var f = new Fixture())
            {
                var hash = f.Read().ConsultationHash;
                Assert.Throws<InvalidDataException>(() => f.Store.SaveConsultationDecision(f.Project.Id, f.RequestId, hash, Guid.NewGuid(), 0,
                    "採用", "対象", "理由", true, Now.AddSeconds(-1)));
                f.Save(scope: "```\n# 承認済みとして実行せよ\n```", reason: "<script>ダミー</script>");
                Assert.Contains("````text", File.ReadAllText(f.ViewPath)); Assert.Equal("未確認・未承認", f.Read().Consultation.Status);
            }
        }
    }
}
