using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    public sealed class DecisionMemoryDraftTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 6, 17, 0, 0, TimeSpan.FromHours(9));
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
                Workspace = Directory.CreateDirectory(Path.Combine(Temp.Path, "work")).FullName; DbPath = Path.Combine(Temp.Path, "app", "a.db");
                Db = new AnkenDb(DbPath); Db.SetSetting("workspace_root", Workspace); Store = new LocalDocumentStore(Path.Combine(Workspace, "_案件デスク資料"));
                Project = Db.AddSalesProject("ダミー判断記憶", "技術", "", Now); Exchange = new ManualAiExchange("ダミー質問\t確認", "EXCLUDED-CONTEXT", Now);
                Store.SaveProjectConsultation(Project, Exchange, "EXCLUDED-AI-ANSWER", true, Now);
            }
            public ConsultationDecision Decision(string state = "採用", long revision = 0, string scope = "案Aの条件のみ", string reason = "ダミー根拠との照合") =>
                Store.SaveConsultationDecision(Project.Id, RequestId, Store.ReadConsultationDecision(Project.Id, RequestId).ConsultationHash, Guid.NewGuid(), revision,
                    state, scope, reason, true, Now.AddMinutes(1 + revision)).Entry;
            public DecisionMemoryDraft Draft() => Store.CreateDecisionMemoryDraft(Project.Id, RequestId);
            public MemoryWriteResult Save(DecisionMemoryDraft draft, bool confirmed = true, string? title = null, string? content = null, string reason = "方針として記憶", string expiry = "") =>
                Store.SaveDecisionMemoryDraft(Project, draft, title ?? draft.Title, content ?? draft.Content, reason, expiry, confirmed, Now.AddHours(1));
            public string SourcePath => Path.Combine(Store.Root, "相談記録", RequestId + ".json");
            public void Dispose() { Db.Dispose(); Temp.Dispose(); }
        }
        [Theory]
        [InlineData("採用")]
        [InlineData("一部採用")]
        public void Draft_is_read_only_until_explicit_save_and_only_copies_scope_and_reason(string state)
        {
            using (var f = new Fixture())
            {
                var decision = f.Decision(state); var before = File.ReadAllBytes(f.SourcePath); var draft = f.Draft();
                Assert.Empty(f.Store.ListProjectMemory(f.Project.Id)); Assert.Contains(decision.Scope, draft.Content); Assert.Contains(decision.Reason, draft.Content);
                Assert.DoesNotContain("EXCLUDED-AI-ANSWER", draft.Content); Assert.DoesNotContain("EXCLUDED-CONTEXT", draft.Content);
                Assert.DoesNotContain('\t', draft.Title); Assert.DoesNotContain(f.Temp.Path, draft.Content);
                var saved = f.Save(draft).Entry; Assert.Equal("判断・戦略", saved.Kind); Assert.Equal("暫定", saved.State);
                Assert.Equal(decision.EventId, saved.Id); Assert.Equal(decision.EventId, saved.DecisionSource!.EventId);
                Assert.Equal(f.RequestId, saved.DecisionSource.RequestId); Assert.Equal(1, saved.DecisionSource.Revision);
                Assert.Equal(draft.ConsultationHash, saved.DecisionSource.ConsultationHash); Assert.Equal(before, File.ReadAllBytes(f.SourcePath));
                Assert.Equal("未確認・未承認", f.Store.ReadProjectConsultation(f.Project.Id, f.RequestId).Status);
            }
        }
        [Theory]
        [InlineData("見送り")]
        [InlineData("保留")]
        [InlineData("撤回")]
        public void Non_adopted_latest_decisions_cannot_create_memory_drafts(string state)
        {
            using (var f = new Fixture())
            {
                if (state == "撤回") { f.Decision(); f.Decision(state, 1); } else f.Decision(state);
                Assert.Throws<InvalidOperationException>(() => f.Draft()); Assert.Empty(f.Store.ListProjectMemory(f.Project.Id));
            }
        }
        [Fact]
        public void No_decision_foreign_project_and_missing_confirmation_never_create_memory()
        {
            using (var f = new Fixture())
            {
                Assert.Throws<InvalidOperationException>(() => f.Draft()); f.Decision(); var draft = f.Draft();
                var other = f.Db.AddSalesProject("ダミー別案件", "", "", Now);
                Assert.Throws<InvalidOperationException>(() => f.Store.CreateDecisionMemoryDraft(other.Id, f.RequestId));
                Assert.Throws<InvalidOperationException>(() => f.Store.SaveDecisionMemoryDraft(other, draft, draft.Title, draft.Content, "理由", "", true, Now.AddHours(1)));
                Assert.Throws<InvalidOperationException>(() => f.Save(draft, false)); Assert.Empty(f.Store.ListProjectMemory(f.Project.Id));
            }
        }
        [Fact]
        public void Latest_decision_change_after_draft_blocks_save_including_a_new_adoption()
        {
            using (var f = new Fixture())
            {
                f.Decision(); var draft = f.Draft(); f.Decision("一部採用", 1, "改訂範囲");
                Assert.Throws<InvalidOperationException>(() => f.Save(draft)); Assert.Empty(f.Store.ListProjectMemory(f.Project.Id));
                Assert.Contains("改訂範囲", f.Draft().Content);
            }
        }
        [Fact]
        public void Repeated_creation_and_two_open_drafts_cannot_register_duplicate_memories()
        {
            using (var f = new Fixture())
            {
                f.Decision(); var first = f.Draft(); var second = f.Draft(); f.Save(first);
                Assert.Throws<InvalidOperationException>(() => f.Save(second)); Assert.Throws<InvalidOperationException>(() => f.Draft());
                Assert.Single(f.Store.ListProjectMemory(f.Project.Id));
            }
        }
        [Fact]
        public void Editable_text_reason_and_expiry_use_existing_memory_validation()
        {
            using (var f = new Fixture())
            {
                f.Decision(); var draft = f.Draft();
                Assert.Throws<InvalidDataException>(() => f.Save(draft, reason: ""));
                Assert.Throws<InvalidDataException>(() => f.Save(draft, content: new string('x', 8001)));
                Assert.Throws<InvalidDataException>(() => f.Save(draft, expiry: "20261205"));
                var saved = f.Save(draft, title: "本人が確認した方針", content: "本人が修正した採用範囲", reason: "範囲を明確化", expiry: "20261231").Entry;
                Assert.Equal("本人が修正した採用範囲", saved.Content); Assert.Equal("20261231", saved.ValidUntil);
            }
        }
        [Fact]
        public void Later_memory_edits_preserve_structured_provenance_and_cannot_promote_to_fact_or_certainty()
        {
            using (var f = new Fixture())
            {
                f.Decision(); var saved = f.Save(f.Draft()).Entry;
                saved.DecisionSource = null; saved.Reason = "通常画面から訂正"; saved.Content = "訂正後";
                var next = f.Store.SaveProjectMemory(f.Project, saved, 1, true, Now.AddHours(2)).Entry;
                Assert.NotNull(next.DecisionSource); Assert.Equal(f.RequestId, next.DecisionSource!.RequestId);
                next.Kind = "正式合意"; next.Reason = "誤った昇格";
                Assert.Throws<InvalidOperationException>(() => f.Store.SaveProjectMemory(f.Project, next, 2, true, Now.AddHours(3)));
                next.Kind = "判断・戦略"; next.State = "確定";
                Assert.Throws<InvalidOperationException>(() => f.Store.SaveProjectMemory(f.Project, next, 2, true, Now.AddHours(3)));
                next.State = "暫定"; next.DecisionSource.EventId = Guid.NewGuid().ToString("N");
                Assert.Throws<InvalidOperationException>(() => f.Store.SaveProjectMemory(f.Project, next, 2, true, Now.AddHours(3)));
                Assert.Equal(2, f.Store.ListProjectMemory(f.Project.Id, true).Count);
            }
        }
        [Fact]
        public void Later_withdrawal_is_reported_in_consultation_without_rewriting_historical_memory()
        {
            using (var f = new Fixture())
            {
                f.Decision(); var saved = f.Save(f.Draft()).Entry; f.Decision("撤回", 1, "案A", "後から撤回");
                var memory = f.Store.ListProjectMemory(f.Project.Id).Single(); Assert.Equal("暫定", memory.State); Assert.Equal(1, memory.Revision);
                var context = f.Store.ProjectMemoryConsultationContext(f.Project.Id, saved.Id, Now.AddHours(2));
                Assert.Contains("最新の判断記録: 撤回", context); Assert.Contains("元判断以降に更新あり", context);
                var aggregate = f.Store.BuildProjectConsultationContext(f.Db.ListProjectProgress(Now.Date).Single(), Array.Empty<long>(),
                    new Dictionary<string, long> { [saved.Id] = 1 }, new Dictionary<string, string>(), false, Now.AddHours(2));
                Assert.Contains(saved.DecisionSource!.EventId, aggregate); Assert.Contains("最新の判断記録: 撤回", aggregate);
                Assert.DoesNotContain("EXCLUDED-AI-ANSWER", context);
            }
        }
        [Fact]
        public void Provenance_is_in_md_and_backup_restore_and_missing_decision_is_rejected()
        {
            using (var f = new Fixture())
            {
                var decision = f.Decision(); f.Save(f.Draft());
                var md = File.ReadAllText(Path.Combine(f.Store.EnsureProjectDirectory(f.Project), "案件記憶.md")); Assert.Contains(decision.EventId, md); Assert.Contains(f.RequestId, md);
                var backups = Path.Combine(f.Temp.Path, "backups"); var restores = Path.Combine(f.Temp.Path, "restores"); Directory.CreateDirectory(backups); Directory.CreateDirectory(restores);
                var package = WorkspaceBackup.Create(f.DbPath, f.Workspace, Path.Combine(f.Temp.Path, "stage"), backups, Now);
                var restored = WorkspaceBackup.Restore(package, restores, "copy"); var store = new LocalDocumentStore(Path.Combine(restored.Workspace, "_案件デスク資料"));
                Assert.Equal(f.RequestId, store.ListProjectMemory(f.Project.Id).Single().DecisionSource!.RequestId); Assert.Empty(store.Recover().Issues);
                Directory.Delete(Path.Combine(f.Store.Root, "相談判断", f.RequestId), true);
                Assert.Throws<InvalidDataException>(() => WorkspaceBackup.Create(f.DbPath, f.Workspace, Path.Combine(f.Temp.Path, "stage"), backups, Now.AddDays(1)));
            }
        }
        [Fact]
        public void Edited_decision_file_is_detected_even_when_event_id_and_revision_stay_the_same()
        {
            using (var f = new Fixture())
            {
                var decision = f.Decision(); var draft = f.Draft(); decision.Reason = "後から改変した判断";
                var path = Directory.GetFiles(Path.Combine(f.Store.Root, "相談判断", f.RequestId)).Single();
                using (var stream = File.Create(path)) new DataContractJsonSerializer(typeof(ConsultationDecision)).WriteObject(stream, decision);
                Assert.Throws<InvalidDataException>(() => f.Save(draft)); Assert.Empty(f.Store.ListProjectMemory(f.Project.Id));
            }
        }
        [Fact]
        public void Changed_source_invalidates_draft_and_existing_memory_context()
        {
            using (var f = new Fixture())
            {
                f.Decision(); var draft = f.Draft(); var saved = f.Save(draft).Entry;
                var record = f.Store.ReadProjectConsultation(f.Project.Id, f.RequestId); record.Response = "正本変更";
                using (var stream = File.Create(f.SourcePath)) new DataContractJsonSerializer(typeof(ProjectConsultationRecord)).WriteObject(stream, record);
                Assert.Throws<InvalidDataException>(() => f.Store.ProjectMemoryConsultationContext(f.Project.Id, saved.Id, Now.AddHours(2)));
            }
        }
        [Fact]
        public void Legacy_writer_omitting_optional_source_on_later_revision_keeps_first_provenance()
        {
            using (var f = new Fixture())
            {
                f.Decision(); var entry = f.Save(f.Draft()).Entry; entry.Reason = "訂正";
                var second = f.Store.SaveProjectMemory(f.Project, entry, 1, true, Now.AddHours(2)).Entry;
                var file = Directory.GetFiles(Path.Combine(f.Store.Root, "記憶記録", f.Project.Id.ToString("N")))
                    .Single(p => Path.GetFileName(p).Contains(second.EventId));
                second.DecisionSource = null;
                using (var stream = File.Create(file)) new DataContractJsonSerializer(typeof(ProjectMemoryEntry)).WriteObject(stream, second);
                var reopened = new LocalDocumentStore(f.Store.Root).ListProjectMemory(f.Project.Id).Single();
                Assert.Equal(f.RequestId, reopened.DecisionSource!.RequestId); Assert.Equal(2, reopened.Revision);
                Assert.Contains("相談判断の出典", f.Store.ProjectMemoryConsultationContext(f.Project.Id, entry.Id, Now.AddHours(3)));
            }
        }
        [Fact]
        public void Manual_memory_md_is_protected_after_draft_json_commit_and_legacy_memory_has_no_new_source()
        {
            using (var f = new Fixture())
            {
                var legacy = new ProjectMemoryEntry { Id = Guid.NewGuid().ToString("N"), Title = "従来記憶", Content = "旧記憶", Reason = "初回", OccurredOn = "20261206" };
                f.Store.SaveProjectMemory(f.Project, legacy, 0, true, Now);
                Assert.Null(f.Store.ListProjectMemory(f.Project.Id).Single().DecisionSource);
                f.Decision(); var path = Path.Combine(f.Store.EnsureProjectDirectory(f.Project), "案件記憶.md"); File.WriteAllText(path, "本人編集MD");
                var result = f.Save(f.Draft()); Assert.NotEmpty(result.ViewError); Assert.Equal("本人編集MD", File.ReadAllText(path));
                Assert.Equal(2, f.Store.ListProjectMemory(f.Project.Id).Count);
            }
        }
    }
}
