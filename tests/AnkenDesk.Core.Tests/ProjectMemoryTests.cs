using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    public sealed class ProjectMemoryTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 6, 1, 0, 0, TimeSpan.FromHours(9));
        private sealed class Fixture : IDisposable
        {
            public TempDir Temp { get; } = new TempDir();
            public AnkenDb Db { get; }
            public LocalDocumentStore Store { get; }
            public SalesProject Project { get; }
            public DocumentReceipt Receipt { get; }
            public string Workspace { get; }
            public string ProjectDirectory => Store.EnsureProjectDirectory(Project);
            public string MemoryDirectory => Path.Combine(Store.Root, "記憶記録", Project.Id.ToString("N"));
            public Fixture()
            {
                Workspace = Directory.CreateDirectory(Path.Combine(Temp.Path, "work")).FullName; Db = new AnkenDb(Path.Combine(Temp.Path, "app", "anken.db")); Db.SetSetting("workspace_root", Workspace);
                Store = new LocalDocumentStore(Path.Combine(Workspace, "_案件デスク資料")); Project = Db.AddSalesProject("ダミー記憶案件", "技術", "", Now);
                var path = Path.Combine(Temp.Path, "DUMMY_根拠.txt"); File.WriteAllText(path, "dummy source"); Receipt = Store.Receive(path, Guid.NewGuid(), Now);
                Store.Assign(Receipt.Id, Project, "技術", "ダミー根拠を関連", Now);
            }
            public ProjectMemoryEntry Input(string kind = "事実", string state = "未確認") => new ProjectMemoryEntry { Id = Guid.NewGuid().ToString("N"), ProjectId = Project.Id.ToString("N"), Title = "ダミー確認事項", Content = "未確認の内容\n二行目", Kind = kind,
                State = state, Reason = "初回記録", OccurredOn = "20261205", SourceReceiptIds = new List<string> { Receipt.Id } };
            public MemoryWriteResult Save(ProjectMemoryEntry input, long revision = 0, bool confirmed = true) => Store.SaveProjectMemory(Project, input, revision, confirmed, Now);
            public void Dispose() { Db.Dispose(); Temp.Dispose(); }
        }
        private static void Tamper(string path, Action<ProjectMemoryEntry> edit)
        {
            var serializer = new DataContractJsonSerializer(typeof(ProjectMemoryEntry)); ProjectMemoryEntry entry;
            using (var stream = File.OpenRead(path)) entry = (ProjectMemoryEntry)serializer.ReadObject(stream)!;
            edit(entry); using (var stream = File.Create(path)) serializer.WriteObject(stream, entry);
        }
        [Fact]
        public void Memory_roundtrip_keeps_kind_state_content_source_and_relative_markdown_links()
        {
            using (var f = new Fixture())
            {
                var result = f.Save(f.Input("相手希望")); Assert.Empty(result.ViewError); Assert.Equal(1, result.Entry.Revision);
                var reopened = new LocalDocumentStore(f.Store.Root); var entry = Assert.Single(reopened.ListProjectMemory(f.Project.Id));
                Assert.Equal("相手希望", entry.Kind); Assert.Equal("未確認", entry.State); Assert.Equal("未確認の内容\n二行目", entry.Content); Assert.True(entry.UserConfirmed);
                var md = File.ReadAllText(Path.Combine(f.ProjectDirectory, "案件記憶.md")); Assert.Contains("相手希望", md); Assert.Contains("未確認", md); Assert.Contains("DUMMY", md);
                var source = Regex.Match(md, @"\[原本\]\(([^)]+)\)").Groups[1].Value; Assert.True(File.Exists(Path.GetFullPath(Path.Combine(f.ProjectDirectory, Uri.UnescapeDataString(source)))));
                Assert.Equal("dummy source", File.ReadAllText(f.Store.OriginalPath(f.Receipt.Id)));
            }
        }
        [Fact]
        public void Editing_appends_versions_and_stale_editor_cannot_overwrite()
        {
            using (var f = new Fixture())
            {
                var first = f.Save(f.Input()).Entry; var second = f.Input(); second.Id = first.Id; second.Content = "確認後の訂正"; second.Reason = "根拠を再確認";
                var saved = f.Save(second, 1).Entry; Assert.Equal(2, saved.Revision); Assert.Equal("確認後の訂正", Assert.Single(f.Store.ListProjectMemory(f.Project.Id)).Content);
                Assert.Throws<InvalidOperationException>(() => f.Save(second, 1)); var history = f.Store.ListProjectMemory(f.Project.Id, true); Assert.Equal(2, history.Count); Assert.Equal("未確認の内容\n二行目", history[0].Content);
            }
        }
        [Fact]
        public void Missing_user_confirmation_does_not_write_or_change_memory()
        {
            using (var f = new Fixture()) { Assert.Throws<InvalidOperationException>(() => f.Save(f.Input(), confirmed: false)); Assert.Empty(f.Store.ListProjectMemory(f.Project.Id)); Assert.False(Directory.Exists(f.MemoryDirectory)); }
        }
        [Theory]
        [InlineData("事実")]
        [InlineData("正式合意")]
        public void Confirmed_facts_and_agreements_need_a_source_or_explicit_verbal_evidence(string kind)
        {
            using (var f = new Fixture())
            {
                var input = f.Input(kind, "確定"); input.SourceReceiptIds.Clear(); Assert.Throws<InvalidDataException>(() => f.Save(input));
                input.EvidenceNote = "ダミー電話で内容を本人確認"; Assert.Equal("確定", f.Save(input).Entry.State);
            }
        }
        [Fact]
        public void Hypotheses_cannot_be_silently_promoted_to_confirmed_facts()
        {
            using (var f = new Fixture()) { Assert.Throws<InvalidDataException>(() => f.Save(f.Input("推測", "確定"))); Assert.Equal("暫定", f.Save(f.Input("推測", "暫定")).Entry.State); }
        }
        [Fact]
        public void Another_projects_or_unlinked_new_sources_are_rejected_but_historical_sources_are_kept()
        {
            using (var f = new Fixture())
            {
                var other = f.Db.AddSalesProject("ダミー別案件", "品質", "", Now);
                var input = f.Input(); input.ProjectId = other.Id.ToString("N"); Assert.Throws<InvalidDataException>(() => f.Save(input));
                f.Store.Unassign(f.Receipt.Id, f.Project, "関連を解除", Now); Assert.Throws<InvalidDataException>(() => f.Save(f.Input()));
                f.Store.Assign(f.Receipt.Id, f.Project, "技術", "再度確認", Now); var first = f.Save(f.Input()).Entry;
                f.Store.Unassign(f.Receipt.Id, f.Project, "関連解除後も根拠を保持", Now); first.Reason = "撤回理由を記録"; first.State = "撤回";
                Assert.Equal(f.Receipt.Id, f.Save(first, 1).Entry.SourceReceiptIds.Single());
            }
        }
        [Fact]
        public void Source_corruption_or_duplicate_source_ids_prevents_new_revision()
        {
            using (var f = new Fixture())
            {
                var input = f.Input(); input.SourceReceiptIds.Add(f.Receipt.Id); Assert.Throws<InvalidDataException>(() => f.Save(input));
                var path = f.Store.OriginalPath(f.Receipt.Id); File.WriteAllText(path, "tampered"); Assert.Throws<InvalidDataException>(() => f.Save(f.Input()));
                Assert.Empty(f.Store.ListProjectMemory(f.Project.Id));
            }
        }
        [Fact]
        public void Expiry_is_a_date_based_display_and_never_rewrites_recorded_state()
        {
            using (var f = new Fixture())
            {
                var input = f.Input(state: "確定"); input.ValidUntil = "20261206"; var entry = f.Save(input).Entry;
                Assert.Equal("確定", entry.EffectiveState(Now)); Assert.Equal("期限切れ（確定）", entry.EffectiveState(Now.AddDays(1)));
                Assert.Equal("確定", f.Store.ListProjectMemory(f.Project.Id).Single().State);
                entry.State = "撤回"; entry.Reason = "無効化"; var withdrawn = f.Save(entry, 1).Entry; Assert.Equal("撤回", withdrawn.EffectiveState(Now.AddYears(1)));
            }
        }
        [Fact]
        public void Withdrawal_and_reopening_preserve_each_reason_and_prior_version()
        {
            using (var f = new Fixture())
            {
                var entry = f.Save(f.Input()).Entry; entry.State = "撤回"; entry.Reason = "前提が変わった"; entry = f.Save(entry, 1).Entry;
                entry.State = "暫定"; entry.Reason = "再確認のため再開"; f.Save(entry, 2);
                var history = f.Store.ListProjectMemory(f.Project.Id, true); Assert.Equal(new[] { "未確認", "撤回", "暫定" }, history.Select(e => e.State));
                Assert.Equal("前提が変わった", history[1].Reason);
            }
        }
        [Fact]
        public void Conflict_reference_is_explicit_and_pins_the_referenced_version()
        {
            using (var f = new Fixture())
            {
                var old = f.Save(f.Input()).Entry; var input = f.Input("相手希望"); input.ConflictingItemId = old.Id;
                var flagged = f.Save(input).Entry; Assert.Equal(1, flagged.ConflictingRevision);
                old.Content = "相手方の追加情報"; old.Reason = "訂正"; f.Save(old, 1); flagged.Reason = "注記だけを訂正"; var saved = f.Save(flagged, 1).Entry;
                Assert.Equal(1, saved.ConflictingRevision);
                var md = File.ReadAllText(Path.Combine(f.ProjectDirectory, "案件記憶.md")); Assert.Contains(old.Id + "-r1", md); Assert.Contains("自動判定ではない", md);
            }
        }
        [Fact]
        public void Self_cross_project_missing_or_nonexistent_conflict_version_is_rejected()
        {
            using (var f = new Fixture())
            {
                var input = f.Input(); input.ConflictingItemId = input.Id; Assert.Throws<InvalidDataException>(() => f.Save(input));
                input = f.Input(); input.ConflictingItemId = Guid.NewGuid().ToString("N"); Assert.Throws<InvalidDataException>(() => f.Save(input));
                var first = f.Save(f.Input()).Entry; input.ConflictingItemId = first.Id; input.ConflictingRevision = 99; Assert.Throws<InvalidDataException>(() => f.Save(input));
            }
        }
        [Theory]
        [InlineData("title")]
        [InlineData("reason")]
        [InlineData("state")]
        [InlineData("date")]
        [InlineData("expiry")]
        [InlineData("content")]
        public void Invalid_memory_fields_are_rejected_before_appending(string field)
        {
            using (var f = new Fixture())
            {
                var input = f.Input();
                switch (field) { case "title": input.Title = ""; break; case "reason": input.Reason = ""; break; case "state": input.State = "未知"; break; case "date": input.OccurredOn = "20261399"; break; case "expiry": input.ValidUntil = "20261201"; break; case "content": input.Content = new string('x', 8001); break; }
                var error = Record.Exception(() => f.Save(input)); Assert.True(error is InvalidDataException || error is FormatException, error?.ToString()); Assert.Empty(f.Store.ListProjectMemory(f.Project.Id));
            }
        }
        [Fact]
        public void Manually_edited_markdown_is_protected_while_saved_revision_is_returned_for_recovery()
        {
            using (var f = new Fixture())
            {
                var first = f.Save(f.Input()).Entry; var path = Path.Combine(f.ProjectDirectory, "案件記憶.md"); File.WriteAllText(path, "本人がMDへ直接追記");
                first.Content = "新しい内容"; first.Reason = "記録の訂正"; var result = f.Save(first, 1);
                Assert.NotEmpty(result.ViewError); Assert.Equal(2, result.Entry.Revision); Assert.Equal("本人がMDへ直接追記", File.ReadAllText(path));
                Assert.Equal(2, f.Store.ListProjectMemory(f.Project.Id, true).Count); Assert.Throws<InvalidOperationException>(() => f.Save(first, 1));
                File.Delete(path); f.Store.RefreshProjectMemory(f.Project.Id, Now); Assert.Contains("新しい内容", File.ReadAllText(path));
            }
        }
        [Fact]
        public void Recovery_regenerates_missing_memory_markdown_without_duplicate_events()
        {
            using (var f = new Fixture())
            {
                f.Save(f.Input()); File.Delete(Path.Combine(f.ProjectDirectory, "案件記憶.md")); File.Delete(Path.Combine(f.ProjectDirectory, "案件記憶履歴.md"));
                Assert.Empty(f.Store.Recover().Issues); Assert.Single(f.Store.ListProjectMemory(f.Project.Id, true)); Assert.True(File.Exists(Path.Combine(f.ProjectDirectory, "案件記憶.md")));
            }
        }
        [Fact]
        public void User_markdown_is_rendered_as_quoted_literal_text_without_forging_new_sections_or_links()
        {
            using (var f = new Fixture())
            {
                var input = f.Input(); input.Content = "## 正式合意\n[外部](https://example.invalid)\n```\n<script>"; f.Save(input);
                var md = File.ReadAllText(Path.Combine(f.ProjectDirectory, "案件記憶.md")); Assert.Contains(@"> \#\# 正式合意", md); Assert.Contains(@"\[外部\]", md); Assert.Contains("&lt;script&gt;", md); Assert.DoesNotContain("\n## 正式合意", md);
            }
        }
        [Fact]
        public void Corrupt_or_missing_history_is_not_silently_overwritten_or_backup_certified()
        {
            using (var f = new Fixture())
            {
                var first = f.Save(f.Input()).Entry; first.Reason = "再確認"; f.Save(first, 1);
                var path = Directory.GetFiles(f.MemoryDirectory).OrderBy(p => p).First(); File.Delete(path); Assert.Throws<InvalidDataException>(() => f.Store.ListProjectMemory(f.Project.Id));
                var backups = Directory.CreateDirectory(Path.Combine(f.Temp.Path, "backups")).FullName;
                Assert.Throws<InvalidDataException>(() => WorkspaceBackup.Create(f.Db.Path, f.Workspace, Path.Combine(f.Temp.Path, "app", "mail-staging"), backups, Now)); Assert.Empty(Directory.GetFileSystemEntries(backups));
            }
        }
        [Fact]
        public void Input_lists_are_copied_and_project_id_in_stored_history_cannot_be_forged()
        {
            using (var f = new Fixture())
            {
                var input = f.Input(); f.Save(input); input.SourceReceiptIds.Clear(); Assert.Single(f.Store.ListProjectMemory(f.Project.Id).Single().SourceReceiptIds);
                var path = Directory.GetFiles(f.MemoryDirectory).Single(); Tamper(path, e => e.ProjectId = Guid.NewGuid().ToString("N")); Assert.Throws<InvalidDataException>(() => f.Store.ListProjectMemory(f.Project.Id));
            }
        }
        [Fact]
        public void Manual_consultation_context_contains_selected_latest_memory_only_and_requires_copy_approval()
        {
            using (var f = new Fixture())
            {
                var selected = f.Save(f.Input()).Entry; selected.Content = "相談に使う最新版"; selected.Reason = "更新"; f.Save(selected, 1);
                var hidden = f.Input(); hidden.Content = "選択していない別記憶の秘密"; f.Save(hidden);
                var context = f.Store.ProjectMemoryConsultationContext(f.Project.Id, selected.Id, Now);
                Assert.Contains("相談に使う最新版", context); Assert.Contains(f.Receipt.Id, context); Assert.DoesNotContain(hidden.Content, context);
                Assert.DoesNotContain("dummy source", context); Assert.DoesNotContain(f.Temp.Path, context);
                var exchange = new ManualAiExchange("ダミー相談", context, Now); Assert.Throws<InvalidOperationException>(() => exchange.TextForCopy(false)); Assert.Contains(context, exchange.TextForCopy(true));
            }
        }
        [Fact]
        public void Expired_context_is_labeled_and_damaged_evidence_blocks_context_generation()
        {
            using (var f = new Fixture())
            {
                var input = f.Input(state: "確定"); input.ValidUntil = "20261205"; var entry = f.Save(input).Entry;
                Assert.Contains("期限切れ（確定）", f.Store.ProjectMemoryConsultationContext(f.Project.Id, entry.Id, Now));
                File.WriteAllText(f.Store.OriginalPath(f.Receipt.Id), "tampered");
                Assert.Throws<InvalidDataException>(() => f.Store.ProjectMemoryConsultationContext(f.Project.Id, entry.Id, Now));
            }
        }
        [Fact]
        public void Backup_roundtrip_keeps_memory_sources_versions_and_current_data_unchanged()
        {
            using (var f = new Fixture())
            {
                var entry = f.Save(f.Input()).Entry; entry.Content = "最新版の内容"; entry.Reason = "追加確認"; f.Save(entry, 1);
                var backups = Directory.CreateDirectory(Path.Combine(f.Temp.Path, "backups")).FullName;
                var package = WorkspaceBackup.Create(f.Db.Path, f.Workspace, Path.Combine(f.Temp.Path, "app", "mail-staging"), backups, Now);
                var parent = Directory.CreateDirectory(Path.Combine(f.Temp.Path, "restores")).FullName; var restored = WorkspaceBackup.Restore(package, parent, "copy");
                var store = new LocalDocumentStore(Path.Combine(restored.Workspace, "_案件デスク資料")); Assert.Equal(2, store.ListProjectMemory(f.Project.Id, true).Count);
                Assert.Equal("最新版の内容", store.ListProjectMemory(f.Project.Id).Single().Content); Assert.Equal("dummy source", File.ReadAllText(store.OriginalPath(f.Receipt.Id)));
                Assert.Equal(2, f.Store.ListProjectMemory(f.Project.Id, true).Count); Assert.Equal(f.Workspace, f.Db.GetSetting("workspace_root"));
            }
        }
    }
}
