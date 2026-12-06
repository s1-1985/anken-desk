using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    public sealed class MemoryDecisionEvidenceTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 6, 18, 0, 0, TimeSpan.FromHours(9));
        private sealed class Fixture : IDisposable
        {
            public TempDir Temp { get; } = new TempDir();
            public AnkenDb Db { get; }
            public LocalDocumentStore Store { get; }
            public SalesProject Project { get; }
            public ManualAiExchange Exchange { get; }
            public ConsultationDecision Decision { get; }
            public ProjectMemoryEntry Memory { get; }
            public string Workspace { get; }
            public string DbPath { get; }
            public string RequestId => Exchange.RequestId.ToString("N");
            public Fixture()
            {
                Workspace = Directory.CreateDirectory(Path.Combine(Temp.Path, "work")).FullName; DbPath = Path.Combine(Temp.Path, "app", "a.db");
                Db = new AnkenDb(DbPath); Db.SetSetting("workspace_root", Workspace); Store = new LocalDocumentStore(Path.Combine(Workspace, "_案件デスク資料"));
                Project = Db.AddSalesProject("ダミー出典案件", "技術", "", Now); Exchange = new ManualAiExchange("ダミー相談", "選択した根拠", Now);
                Store.SaveProjectConsultation(Project, Exchange, "元のダミー回答", true, Now);
                Decision = Update("一部採用", 0, "案Aのみ", "当初理由");
                var draft = Store.CreateDecisionMemoryDraft(Project.Id, RequestId);
                Memory = Store.SaveDecisionMemoryDraft(Project, draft, draft.Title, draft.Content, "記憶に残す", "", true, Now.AddMinutes(5)).Entry;
            }
            public ConsultationDecision Update(string state, long revision, string scope, string reason) => Store.SaveConsultationDecision(Project.Id, RequestId,
                Store.ReadConsultationDecision(Project.Id, RequestId).ConsultationHash, Guid.NewGuid(), revision, state, scope, reason, true, Now.AddMinutes(revision + 1)).Entry;
            public MemoryDecisionEvidence Resolve(long revision = 1) => Store.ResolveMemoryDecisionEvidence(Project.Id, Memory.Id, revision);
            public string SourcePath => Path.Combine(Store.Root, "相談記録", RequestId + ".json");
            public string DecisionPath => Directory.GetFiles(Path.Combine(Store.Root, "相談判断", RequestId)).Single();
            public void Dispose() { Db.Dispose(); Temp.Dispose(); }
        }
        [Fact]
        public void Resolves_saved_memory_to_exact_source_and_decision_without_writing_files()
        {
            using (var f = new Fixture())
            {
                var paths = Directory.GetFiles(f.Store.Root, "*", SearchOption.AllDirectories).Where(p => Path.GetFileName(p) != "保管.lock").ToArray();
                var bytes = paths.ToDictionary(p => p, File.ReadAllBytes); var result = f.Resolve();
                Assert.Equal(f.Memory.Id, result.Memory.Id); Assert.Equal(f.RequestId, result.Consultation.RequestId);
                Assert.Equal(f.Decision.EventId, result.ReferencedDecision.EventId); Assert.Equal(f.Decision.EventId, result.LatestDecision.EventId);
                Assert.False(result.HasLaterDecision); Assert.Equal("元のダミー回答", result.Consultation.Response);
                foreach (var path in paths) Assert.Equal(bytes[path], File.ReadAllBytes(path));
                Assert.Equal(paths.OrderBy(p => p), Directory.GetFiles(f.Store.Root, "*", SearchOption.AllDirectories).Where(p => Path.GetFileName(p) != "保管.lock").OrderBy(p => p));
                Assert.Equal("暫定", f.Store.ListProjectMemory(f.Project.Id).Single().State);
            }
        }
        [Theory]
        [InlineData("撤回")]
        [InlineData("見送り")]
        [InlineData("一部採用")]
        public void Separates_pinned_decision_from_latest_scoped_decision_without_rewriting_memory(string state)
        {
            using (var f = new Fixture())
            {
                var latest = f.Update(state, 1, "案Bについての判断", "追加情報による判断"); var result = f.Resolve();
                Assert.True(result.HasLaterDecision); Assert.Equal("案Aのみ", result.ReferencedDecision.Scope);
                Assert.Equal("当初理由", result.ReferencedDecision.Reason); Assert.Equal(latest.EventId, result.LatestDecision.EventId);
                Assert.Contains("元判断以降に更新あり", result.DecisionText()); Assert.Contains("この記録の対象範囲についてのみ", result.DecisionText());
                Assert.Contains("案Bについての判断", result.DecisionText()); Assert.Equal("暫定", result.Memory.State); Assert.Equal(1, result.Memory.Revision);
            }
        }
        [Fact]
        public void Stale_memory_selection_fails_instead_of_silently_displaying_a_new_revision()
        {
            using (var f = new Fixture())
            {
                var input = f.Store.ListProjectMemory(f.Project.Id).Single(); input.Content = "訂正した記憶"; input.Reason = "確認後訂正";
                f.Store.SaveProjectMemory(f.Project, input, 1, true, Now.AddMinutes(10));
                Assert.Throws<InvalidOperationException>(() => f.Resolve()); Assert.Equal("訂正した記憶", f.Resolve(2).Memory.Content);
            }
        }
        [Fact]
        public void Other_project_unknown_memory_invalid_id_and_unsaved_revision_never_resolve_sources()
        {
            using (var f = new Fixture())
            {
                var other = f.Db.AddSalesProject(f.Project.Name, "", "", Now);
                Assert.Throws<InvalidOperationException>(() => f.Store.ResolveMemoryDecisionEvidence(other.Id, f.Memory.Id, 1));
                Assert.Throws<InvalidOperationException>(() => f.Store.ResolveMemoryDecisionEvidence(f.Project.Id, Guid.NewGuid().ToString("N"), 1));
                Assert.Throws<InvalidDataException>(() => f.Store.ResolveMemoryDecisionEvidence(f.Project.Id, "../other", 1));
                Assert.Throws<ArgumentException>(() => f.Resolve(0));
            }
        }
        [Fact]
        public void Ordinary_memory_does_not_guess_a_source_from_its_text_or_title()
        {
            using (var f = new Fixture())
            {
                var entry = new ProjectMemoryEntry { Id = Guid.NewGuid().ToString("N"), Title = f.Memory.Title, Content = f.RequestId,
                    EvidenceNote = f.RequestId, Reason = "手動記憶", OccurredOn = "20261206" };
                f.Store.SaveProjectMemory(f.Project, entry, 0, true, Now.AddMinutes(10));
                Assert.Throws<InvalidOperationException>(() => f.Store.ResolveMemoryDecisionEvidence(f.Project.Id, entry.Id, 1));
            }
        }
        [Fact]
        public void Missing_or_manually_changed_display_md_is_ignored_in_favor_of_canonical_json()
        {
            using (var f = new Fixture())
            {
                var sourceMd = Path.Combine(f.Store.Root, "相談全文", "20261206　" + f.RequestId + ".md");
                File.WriteAllText(sourceMd, "FALSE-MD-ANSWER");
                var result = f.Resolve(); Assert.Equal("元のダミー回答", result.Consultation.Response);
                Assert.DoesNotContain("FALSE-MD-ANSWER", result.Consultation.Transcript());
                File.Delete(sourceMd); Assert.Equal(f.RequestId, f.Resolve().Consultation.RequestId);
            }
        }
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Modified_consultation_or_decision_json_is_rejected(bool consultation)
        {
            using (var f = new Fixture())
            {
                if (consultation)
                {
                    var source = f.Store.ReadProjectConsultation(f.Project.Id, f.RequestId); source.Response = "書換え回答";
                    using (var stream = File.Create(f.SourcePath)) new DataContractJsonSerializer(typeof(ProjectConsultationRecord)).WriteObject(stream, source);
                }
                else
                {
                    var decision = f.Decision; var path = f.DecisionPath; decision.Reason = "書換え理由";
                    using (var stream = File.Create(path)) new DataContractJsonSerializer(typeof(ConsultationDecision)).WriteObject(stream, decision);
                }
                Assert.Throws<InvalidDataException>(() => f.Resolve());
            }
        }
        [Fact]
        public void Missing_decision_is_not_replaced_with_some_other_record()
        {
            using (var f = new Fixture())
            {
                File.Delete(f.DecisionPath); Assert.Throws<InvalidDataException>(() => f.Resolve());
            }
        }
        [Fact]
        public void Resolver_uses_saved_fields_and_shows_expiry_and_untrusted_answer_status()
        {
            using (var f = new Fixture())
            {
                var result = f.Resolve(); Assert.Contains("保存済み記憶", result.MemoryText(Now));
                Assert.Contains("正式合意", result.DecisionText()); Assert.Contains("未確認・未承認", result.Consultation.Transcript());
                Assert.DoesNotContain(f.Temp.Path, result.MemoryText(Now)); Assert.DoesNotContain(f.Temp.Path, result.DecisionText());
                result.Memory.Content = "画面上の編集だけ"; Assert.DoesNotContain("画面上の編集だけ", f.Resolve().Memory.Content);
            }
        }
        [Fact]
        public void Resolution_after_backup_restore_uses_same_ids_from_a_different_root()
        {
            using (var f = new Fixture())
            {
                var backups = Path.Combine(f.Temp.Path, "backups"); var restores = Path.Combine(f.Temp.Path, "restores"); Directory.CreateDirectory(backups); Directory.CreateDirectory(restores);
                var package = WorkspaceBackup.Create(f.DbPath, f.Workspace, Path.Combine(f.Temp.Path, "stage"), backups, Now);
                var restored = WorkspaceBackup.Restore(package, restores, "copy"); var store = new LocalDocumentStore(Path.Combine(restored.Workspace, "_案件デスク資料"));
                var result = store.ResolveMemoryDecisionEvidence(f.Project.Id, f.Memory.Id, 1);
                Assert.Equal(f.Decision.EventId, result.ReferencedDecision.EventId); Assert.Equal("元のダミー回答", result.Consultation.Response);
            }
        }
    }
}
