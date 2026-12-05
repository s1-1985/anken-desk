using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    public sealed class ClassificationRuleTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 5, 22, 0, 0, TimeSpan.FromHours(9));
        private sealed class Fixture : IDisposable
        {
            public TempDir Temp { get; } = new TempDir();
            public string Workspace { get; }
            public AnkenDb Db { get; }
            public LocalDocumentStore Store { get; }
            public SalesProject Project { get; }
            public DocumentReceipt Receipt { get; }
            public Fixture()
            {
                Workspace = Directory.CreateDirectory(Path.Combine(Temp.Path, "work")).FullName;
                Db = new AnkenDb(Path.Combine(Temp.Path, "app", "anken.db")); Db.SetSetting("workspace_root", Workspace);
                Store = new LocalDocumentStore(Path.Combine(Workspace, "_案件デスク資料"));
                Project = Db.AddSalesProject("ダミー営業案件", "技術", "", Now); Receipt = Receive("DUMMY-001_仕様.PDF");
            }
            public DocumentReceipt Receive(string name, string content = "dummy content")
            { var path = Path.Combine(Temp.Path, name); File.WriteAllText(path, content); return Store.Receive(path, Guid.NewGuid(), Now); }
            public ClassificationRule Input(bool automatic = false, string words = "dummy 仕様", string extension = "PDF", SalesProject? project = null, string category = "技術") =>
                new ClassificationRule { Name = "ダミー規則", Words = words, Extension = extension, ProjectId = (project ?? Project).Id.ToString("N"), Category = category,
                    Automatic = automatic, Reason = "ダミー条件を確認", SourceReceiptId = Receipt.Id };
            public ClassificationRule Rule(bool automatic = false, string words = "dummy 仕様", string extension = "PDF", SalesProject? project = null, string category = "技術") =>
                Store.SaveClassificationRule(Input(automatic, words, extension, project, category), 0, Now);
            public ClassificationSuggestion Suggest(DocumentReceipt? receipt = null) => Store.SuggestClassification((receipt ?? Receipt).Id, Db.ListSalesProjects());
            public bool Automatic(DocumentReceipt? receipt = null) => Store.ApplyAutomaticClassification((receipt ?? Receipt).Id, Db.ListSalesProjects(), Now);
            public void Apply(ClassificationSuggestion suggestion, ClassificationCandidate? chosen = null)
            { chosen ??= suggestion.Candidates[0]; Store.ApplyClassificationSuggestion(suggestion.ReceiptId, chosen.ProjectId, chosen.Category, suggestion.ReviewToken, Db.ListSalesProjects(), Now); }
            public void Dispose() { Db.Dispose(); Temp.Dispose(); }
        }
        [Fact]
        public void Default_is_suggestion_only_and_requires_all_filename_terms_and_exact_extension()
        {
            using (var f = new Fixture())
            {
                var rule = f.Rule(); Assert.False(rule.Automatic); Assert.Equal(".pdf", rule.Extension);
                Assert.Single(f.Suggest().Candidates); Assert.False(f.Automatic()); Assert.Empty(f.Store.ListAssignments());
                Assert.Empty(f.Suggest(f.Receive("DUMMY-001_回答.pdf")).Candidates);
                Assert.Empty(f.Suggest(f.Receive("DUMMY-001_仕様.txt")).Candidates);
                var preview = f.Suggest(); f.Apply(preview); var assignment = Assert.Single(f.Store.ListAssignments());
                Assert.Contains(rule.Id + "@1", assignment.Reason); Assert.Contains("本人確認", assignment.Reason);
            }
        }
        [Fact]
        public void Automatic_single_target_is_idempotent_preserves_source_and_records_rule_revision()
        {
            using (var f = new Fixture())
            {
                var rule = f.Rule(true); var originalPath = f.Store.OriginalPath(f.Receipt.Id); var originalName = f.Receipt.StoredName;
                Assert.True(f.Automatic()); Assert.False(f.Automatic());
                Assert.Single(f.Store.ListAssignments()); Assert.Single(Directory.GetFiles(Path.Combine(f.Store.Root, "関連付け記録")));
                Assert.Contains("自動", f.Store.ListAssignments()[0].Reason); Assert.Contains(rule.Id + "@1", f.Store.ListAssignments()[0].Reason);
                Assert.Equal(originalName, f.Store.ListReceipts().Single().StoredName); Assert.Equal(originalPath, f.Store.OriginalPath(f.Receipt.Id));
                Assert.Equal("dummy content", File.ReadAllText(Path.Combine(f.Temp.Path, f.Receipt.OriginalName)));
            }
        }
        [Fact]
        public void Different_projects_are_ambiguous_until_the_user_selects_a_candidate()
        {
            using (var f = new Fixture())
            {
                f.Rule(true); var other = f.Db.AddSalesProject("ダミー別案件", "品質", "", Now); f.Rule(true, project: other);
                Assert.False(f.Automatic()); var preview = f.Suggest(); Assert.Equal(2, preview.Candidates.Count);
                f.Apply(preview, preview.Candidates.Single(c => c.ProjectId == other.Id));
                Assert.Equal(other.Id.ToString("N"), Assert.Single(f.Store.ListAssignments()).ProjectId);
            }
        }
        [Fact]
        public void Different_categories_on_the_same_project_are_also_ambiguous()
        {
            using (var f = new Fixture()) { f.Rule(true); f.Rule(true, category: "見積"); Assert.False(f.Automatic()); Assert.Equal(2, f.Suggest().Candidates.Count); }
        }
        [Fact]
        public void Same_target_rules_group_together_but_any_suggestion_only_rule_blocks_automatic_apply()
        {
            using (var f = new Fixture())
            {
                var first = f.Rule(true); var second = f.Rule(true, words: "DUMMY-001"); Assert.Single(f.Suggest().Candidates);
                Assert.True(f.Automatic()); var reason = f.Store.ListAssignments().Single().Reason; Assert.Contains(first.Id, reason); Assert.Contains(second.Id, reason);
                var another = f.Receive("DUMMY-001_仕様_改訂.pdf"); f.Rule(false); Assert.False(f.Automatic(another));
            }
        }
        [Fact]
        public void Pausing_and_revising_a_rule_keeps_history_and_survives_reopening_the_store()
        {
            using (var f = new Fixture())
            {
                var rule = f.Rule(true); rule.Enabled = false; rule.Reason = "停止を確認"; var paused = f.Store.SaveClassificationRule(rule, 1, Now.AddHours(1));
                Assert.Empty(f.Suggest().Candidates); Assert.False(f.Automatic());
                var reopened = new LocalDocumentStore(f.Store.Root); Assert.False(reopened.ListClassificationRules().Single().Enabled);
                var history = reopened.ListClassificationRules(true); Assert.Equal(2, history.Count); Assert.True(history[0].Enabled); Assert.Equal(2, paused.Revision);
                Assert.Equal(f.Receipt.Id, paused.SourceReceiptId);
            }
        }
        [Fact]
        public void Concurrent_rule_save_is_rejected_and_does_not_append_a_stale_revision()
        {
            using (var f = new Fixture())
            {
                var rule = f.Rule(); rule.Name = "改訂"; f.Store.SaveClassificationRule(rule, 1, Now);
                Assert.Throws<InvalidOperationException>(() => f.Store.SaveClassificationRule(rule, 1, Now)); Assert.Equal(2, f.Store.ListClassificationRules(true).Count);
            }
        }
        [Fact]
        public void Changing_a_rule_after_review_invalidates_the_choice_before_creating_a_project_folder()
        {
            using (var f = new Fixture())
            {
                var rule = f.Rule(); var preview = f.Suggest(); rule.Automatic = true; rule.Reason = "自動化を明示"; f.Store.SaveClassificationRule(rule, 1, Now);
                Assert.Throws<InvalidOperationException>(() => f.Apply(preview)); Assert.Empty(f.Store.ListAssignments());
                Assert.Empty(Directory.GetDirectories(Path.Combine(f.Store.Root, "営業案件")));
            }
        }
        [Fact]
        public void Closed_or_missing_projects_cannot_be_applied_and_block_automatic_ambiguity_resolution()
        {
            using (var f = new Fixture())
            {
                f.Rule(true); var preview = f.Suggest(); var p = f.Db.GetSalesProject(f.Project.Id)!;
                f.Db.UpdateSalesProject(p.Id, p.Revision, p.Name, p.Kind, p.Purpose, true, Now);
                Assert.False(f.Automatic()); Assert.False(f.Suggest().Candidates[0].Available); Assert.Throws<InvalidOperationException>(() => f.Apply(preview));
                Assert.False(f.Store.ApplyAutomaticClassification(f.Receipt.Id, Array.Empty<SalesProject>(), Now));
                var other = f.Db.AddSalesProject("ダミー継続案件", "技術", "", Now); f.Rule(true, project: other); Assert.False(f.Automatic());
            }
        }
        [Fact]
        public void Manual_assignment_to_another_project_and_prior_unlink_are_never_overridden()
        {
            using (var f = new Fixture())
            {
                f.Rule(true); var other = f.Db.AddSalesProject("ダミー手動案件", "技術", "", Now);
                f.Store.Assign(f.Receipt.Id, other, "その他", "本人指定", Now); Assert.False(f.Automatic());
                f.Store.Unassign(f.Receipt.Id, other, "本人の解除", Now); Assert.False(f.Automatic()); Assert.True(f.Suggest().HasAssignmentHistory);
                Assert.Throws<InvalidOperationException>(() => f.Apply(f.Suggest())); Assert.Empty(f.Store.ListAssignments());
            }
        }
        [Fact]
        public void Forged_review_token_or_unmatched_target_is_rejected()
        {
            using (var f = new Fixture())
            {
                f.Rule(); var preview = f.Suggest();
                Assert.Throws<InvalidOperationException>(() => f.Store.ApplyClassificationSuggestion(f.Receipt.Id, f.Project.Id, "技術", "invalid", f.Db.ListSalesProjects(), Now));
                Assert.Throws<InvalidOperationException>(() => f.Store.ApplyClassificationSuggestion(f.Receipt.Id, f.Project.Id, "その他", preview.ReviewToken, f.Db.ListSalesProjects(), Now));
                Assert.Empty(f.Store.ListAssignments());
            }
        }
        [Fact]
        public void Rules_use_each_receipts_original_name_even_when_content_is_shared_with_another_name()
        {
            using (var f = new Fixture())
            {
                f.Rule(true); var a = f.Receive("OTHER.txt"); var b = f.Receive("DUMMY-002_仕様.pdf"); Assert.Equal(a.Hash, b.Hash);
                Assert.Equal(a.StoredName, b.StoredName); Assert.False(f.Automatic(a)); Assert.True(f.Automatic(b));
            }
        }
        [Fact]
        public void Corrupt_rule_json_keeps_new_receipt_unclassified_and_refuses_backup_certification()
        {
            using (var f = new Fixture())
            {
                f.Rule(true); var path = Directory.GetFiles(Path.Combine(f.Store.Root, "分類規則")).Single(); File.WriteAllText(path, "broken-json");
                var receipt = f.Receive("DUMMY-003_仕様.pdf"); Assert.Throws<SerializationException>(() => f.Automatic(receipt));
                Assert.Equal("dummy content", File.ReadAllText(f.Store.OriginalPath(receipt.Id))); Assert.Empty(f.Store.ListAssignments());
                var backups = Directory.CreateDirectory(Path.Combine(f.Temp.Path, "backups")).FullName;
                Assert.Throws<SerializationException>(() => WorkspaceBackup.Create(f.Db.Path, f.Workspace, Path.Combine(f.Temp.Path, "app", "mail-staging"), backups, Now));
                Assert.Empty(Directory.GetFileSystemEntries(backups));
            }
        }
        [Fact]
        public void Rule_history_gap_is_not_silently_treated_as_a_new_rule()
        {
            using (var f = new Fixture())
            {
                var rule = f.Rule(true); rule.Enabled = false; f.Store.SaveClassificationRule(rule, 1, Now);
                File.Delete(Directory.GetFiles(Path.Combine(f.Store.Root, "分類規則")).OrderBy(p => p).First());
                Assert.Throws<InvalidDataException>(() => f.Suggest()); Assert.Empty(f.Store.ListAssignments());
            }
        }
        [Theory]
        [InlineData("")]
        [InlineData(" ")]
        [InlineData("A")]
        public void Empty_or_overly_broad_filename_conditions_are_rejected(string words)
        {
            using (var f = new Fixture()) { Assert.Throws<ArgumentException>(() => f.Rule(words: words)); Assert.Empty(f.Store.ListClassificationRules()); }
        }
        [Theory]
        [InlineData("../pdf")]
        [InlineData("*.pdf")]
        [InlineData(".")]
        [InlineData(".p/f")]
        public void Extension_paths_and_wildcards_are_rejected(string extension)
        {
            using (var f = new Fixture()) Assert.Throws<ArgumentException>(() => f.Rule(extension: extension));
        }
        [Fact]
        public void Invalid_target_category_or_source_receipt_is_rejected_without_writing_a_rule()
        {
            using (var f = new Fixture())
            {
                var input = f.Input(); input.ProjectId = "../outside"; Assert.Throws<InvalidDataException>(() => f.Store.SaveClassificationRule(input, 0, Now));
                input = f.Input(); input.Category = "未知"; Assert.Throws<InvalidDataException>(() => f.Store.SaveClassificationRule(input, 0, Now));
                input = f.Input(); input.SourceReceiptId = Guid.NewGuid().ToString("N"); Assert.Throws<FileNotFoundException>(() => f.Store.SaveClassificationRule(input, 0, Now));
                Assert.Empty(f.Store.ListClassificationRules());
            }
        }
        [Fact]
        public void Save_copies_input_and_normalizes_words_and_extension_without_implicit_learning()
        {
            using (var f = new Fixture())
            {
                var input = f.Input(words: " dummy　DUMMY\t仕様 ", extension: " PDF "); var saved = f.Store.SaveClassificationRule(input, 0, Now);
                input.Name = "呼出側だけの変更"; Assert.Equal("dummy 仕様", saved.Words); Assert.Equal(".pdf", saved.Extension);
                Assert.Equal("ダミー規則", f.Store.ListClassificationRules().Single().Name);
                var other = f.Receive("OTHER.pdf"); f.Store.Assign(other.Id, f.Project, "技術", "本人の訂正", Now); Assert.Single(f.Store.ListClassificationRules());
            }
        }
        [Fact]
        public void More_than_twenty_matching_rules_remain_unclassified_until_conditions_are_narrowed()
        {
            using (var f = new Fixture())
            {
                for (var i = 0; i < 21; i++) f.Rule(true);
                Assert.True(f.Suggest().TooManyMatches); Assert.False(f.Automatic()); Assert.Throws<InvalidOperationException>(() => f.Apply(f.Suggest()));
            }
        }
        [Fact]
        public void Filename_matching_is_literal_and_extension_can_be_omitted()
        {
            using (var f = new Fixture())
            {
                f.Rule(true, words: "[1]", extension: ""); Assert.True(f.Automatic(f.Receive("DUMMY[1].txt")));
                Assert.Empty(f.Suggest(f.Receive("DUMMY1.txt")).Candidates);
            }
        }
        [Fact]
        public void Backup_roundtrip_keeps_rule_revisions_source_receipt_and_automatic_behavior()
        {
            using (var f = new Fixture())
            {
                var rule = f.Rule(); rule.Automatic = true; rule.Reason = "自動適用を明示"; f.Store.SaveClassificationRule(rule, 1, Now);
                var backups = Directory.CreateDirectory(Path.Combine(f.Temp.Path, "backups")).FullName;
                var package = WorkspaceBackup.Create(f.Db.Path, f.Workspace, Path.Combine(f.Temp.Path, "app", "mail-staging"), backups, Now);
                var restores = Directory.CreateDirectory(Path.Combine(f.Temp.Path, "restores")).FullName;
                var result = WorkspaceBackup.Restore(package, restores, "copy");
                using (var db = new AnkenDb(Path.Combine(result.DataDirectory, "anken.db")))
                {
                    var store = new LocalDocumentStore(Path.Combine(result.Workspace, "_案件デスク資料")); Assert.Equal(2, store.ListClassificationRules(true).Count);
                    Assert.Equal(f.Receipt.Id, store.ListClassificationRules().Single().SourceReceiptId);
                    Assert.True(store.ApplyAutomaticClassification(f.Receipt.Id, db.ListSalesProjects(), Now));
                    Assert.Contains(rule.Id + "@2", Assert.Single(store.ListAssignments()).Reason);
                }
                Assert.Empty(f.Store.ListAssignments());
            }
        }
    }
}
