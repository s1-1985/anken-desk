using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    public sealed class LocalDocumentStoreTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 5, 19, 0, 0, TimeSpan.FromHours(9));
        private static string Source(TempDir temp, string name = "DUMMY-001.txt", string text = "ダミー原本")
        { var path = Path.Combine(temp.Path, name); File.WriteAllText(path, text); return path; }
        private static string Root(TempDir temp) => Path.Combine(temp.Path, "store");
        private static SalesProject Project(TempDir temp, string name = "ダミー案件")
        { using (var db = new AnkenDb(Path.Combine(temp.Path, "a.db"))) return db.AddSalesProject(name, "技術", "", Now); }
        private static string ReceiptFile(TempDir temp, string id) => Path.Combine(Root(temp), "受領記録", id + ".json");
        private static void Tamper<T>(string path, Action<T> edit)
        {
            T item;
            var serializer = new DataContractJsonSerializer(typeof(T));
            using (var stream = File.OpenRead(path)) item = (T)serializer.ReadObject(stream)!;
            edit(item);
            using (var stream = File.Create(path)) serializer.WriteObject(stream, item);
        }

        [Fact]
        public void Receive_preserves_source_and_records_explicit_date_name_and_hash_without_database()
        {
            using (var t = new TempDir())
            {
                var source = Source(t); var modified = File.GetLastWriteTimeUtc(source);
                var store = new LocalDocumentStore(Root(t));
                var receipt = store.Receive(source, Guid.NewGuid(), Now, new DateTime(2026, 11, 30));
                Assert.Equal("20261130　DUMMY-001.txt", receipt.StoredName);
                Assert.Equal("本人指定", receipt.DateBasis);
                Assert.Equal("ダミー原本", File.ReadAllText(store.OriginalPath(receipt.Id)));
                Assert.Equal("ダミー原本", File.ReadAllText(source));
                Assert.Equal(modified, File.GetLastWriteTimeUtc(source));
                Assert.Single(store.ListReceipts());
                Assert.Equal(64, receipt.Hash.Length);
                Assert.Equal(receipt.Id, new LocalDocumentStore(Root(t)).ListReceipts().Single().Id);
            }
        }

        [Fact]
        public void Identical_content_shares_one_original_but_records_each_receipt_and_original_name()
        {
            using (var t = new TempDir())
            {
                var store = new LocalDocumentStore(Root(t));
                var a = store.Receive(Source(t), Guid.NewGuid(), Now);
                var b = store.Receive(Source(t, "別名.txt"), Guid.NewGuid(), Now.AddDays(1));
                Assert.Equal(a.Hash, b.Hash); Assert.NotEqual(a.Id, b.Id);
                Assert.Equal(a.StoredName, b.StoredName);
                Assert.Equal("別名.txt", b.OriginalName);
                Assert.Equal("20261206", b.DocumentDate);
                Assert.Equal("取込日（暫定）", b.DateBasis);
                Assert.Equal(2, store.ListReceipts().Count);
                Assert.Single(Directory.GetDirectories(Path.Combine(Root(t), "原本")));
                Assert.Equal(store.OriginalPath(a.Id), store.OriginalPath(b.Id));
            }
        }

        [Fact]
        public void Modified_content_with_same_filename_is_retained_as_a_separate_original()
        {
            using (var t = new TempDir())
            {
                var store = new LocalDocumentStore(Root(t)); var source = Source(t);
                var old = store.Receive(source, Guid.NewGuid(), Now);
                File.WriteAllText(source, "ダミー改訂版");
                var revised = store.Receive(source, Guid.NewGuid(), Now.AddMinutes(1));
                Assert.NotEqual(old.Hash, revised.Hash);
                Assert.Equal("ダミー原本", File.ReadAllText(store.OriginalPath(old.Id)));
                Assert.Equal("ダミー改訂版", File.ReadAllText(store.OriginalPath(revised.Id)));
            }
        }

        [Fact]
        public void Retrying_same_receipt_is_idempotent_even_after_source_is_gone_and_reusing_id_is_rejected()
        {
            using (var t = new TempDir())
            {
                var store = new LocalDocumentStore(Root(t)); var source = Source(t); var id = Guid.NewGuid();
                var first = store.Receive(source, id, Now); File.Delete(source);
                Assert.Equal(first.Id, store.Receive(source, id, Now.AddHours(1)).Id);
                Assert.Single(store.ListReceipts());
                Assert.Throws<InvalidOperationException>(() => store.Receive(Source(t, "OTHER.txt"), id, Now));
            }
        }

        [Fact]
        public void One_original_can_link_to_two_projects_and_markdown_links_resolve_to_originals()
        {
            using (var t = new TempDir())
            {
                var store = new LocalDocumentStore(Root(t)); var receipt = store.Receive(Source(t), Guid.NewGuid(), Now);
                var a = Project(t, "案件A"); var b = Project(t, "案件B");
                store.Assign(receipt.Id, a, "技術", "確認用", Now);
                store.Assign(receipt.Id, b, "図面・仕様書", "共通資料", Now.AddMinutes(1));
                Assert.Equal(2, store.ListAssignments().Count);
                Assert.Single(Directory.GetDirectories(Path.Combine(Root(t), "原本")));
                var directory = store.EnsureProjectDirectory(a);
                var md = File.ReadAllText(Path.Combine(directory, "資料一覧.md"));
                var target = Regex.Match(md, @"\[原本\]\(([^)]+)\)").Groups[1].Value;
                Assert.Equal(store.OriginalPath(receipt.Id), Path.GetFullPath(Path.Combine(directory, Uri.UnescapeDataString(target))));
                Assert.True(File.Exists(Path.Combine(directory, "技術", "資料一覧.md")));
                Assert.Contains(receipt.Id, File.ReadAllText(Path.Combine(directory, "案件経過ログ.md")));
            }
        }

        [Fact]
        public void Reclassification_and_unlink_preserve_history_and_do_not_delete_originals()
        {
            using (var t = new TempDir())
            {
                var store = new LocalDocumentStore(Root(t)); var receipt = store.Receive(Source(t), Guid.NewGuid(), Now); var project = Project(t);
                store.Assign(receipt.Id, project, "技術", "初回", Now);
                store.Assign(receipt.Id, project, "見積", "分類訂正", Now.AddMinutes(1));
                store.Assign(receipt.Id, project, "見積", "同じ操作", Now.AddMinutes(2));
                Assert.Equal(2, Directory.GetFiles(Path.Combine(Root(t), "関連付け記録"), "*.json").Length);
                Assert.Equal("見積", Assert.Single(store.ListAssignments()).Category);
                store.Unassign(receipt.Id, project, "誤った案件だった", Now.AddMinutes(3));
                Assert.Empty(store.ListAssignments());
                Assert.True(File.Exists(store.OriginalPath(receipt.Id)));
                var log = File.ReadAllText(Path.Combine(store.EnsureProjectDirectory(project), "案件経過ログ.md"));
                Assert.Contains("分類訂正", log); Assert.Contains("誤った案件だった", log);
                Assert.Equal(3, Directory.GetFiles(Path.Combine(Root(t), "関連付け記録"), "*.json").Length);
            }
        }

        [Fact]
        public void Recovery_repairs_receipt_after_original_publication_was_interrupted()
        {
            using (var t = new TempDir())
            {
                var store = new LocalDocumentStore(Root(t)); var id = Guid.NewGuid(); var source = Source(t);
                var obstacle = ReceiptFile(t, id.ToString("N")); Directory.CreateDirectory(obstacle);
                Assert.ThrowsAny<IOException>(() => store.Receive(source, id, Now));
                Assert.Single(Directory.GetDirectories(Path.Combine(Root(t), "原本")));
                Directory.Delete(obstacle); File.Delete(source);
                var result = new LocalDocumentStore(Root(t)).Recover();
                Assert.Empty(result.Issues); Assert.Equal(1, result.RecoveredReceipts);
                Assert.Single(store.ListReceipts());
                Assert.Equal(0, store.Recover().RecoveredReceipts);
            }
        }

        [Fact]
        public void Recovery_repairs_a_duplicate_receipt_from_complete_staging_without_recopied_source()
        {
            using (var t = new TempDir())
            {
                var store = new LocalDocumentStore(Root(t)); var source = Source(t);
                store.Receive(source, Guid.NewGuid(), Now);
                var id = Guid.NewGuid(); var obstacle = ReceiptFile(t, id.ToString("N")); Directory.CreateDirectory(obstacle);
                Assert.ThrowsAny<IOException>(() => store.Receive(source, id, Now.AddMinutes(1)));
                Directory.Delete(obstacle); File.Delete(source);
                var result = store.Recover();
                Assert.Empty(result.Issues); Assert.Equal(1, result.RecoveredReceipts);
                Assert.Equal(2, store.ListReceipts().Count);
                Assert.Empty(Directory.GetDirectories(Path.Combine(Root(t), "保全中")));
            }
        }

        [Fact]
        public void Incomplete_copy_is_reported_and_kept_instead_of_being_silently_deleted()
        {
            using (var t = new TempDir())
            {
                var store = new LocalDocumentStore(Root(t)); var id = Guid.NewGuid().ToString("N");
                var stage = Path.Combine(Root(t), "保全中", id); Directory.CreateDirectory(stage);
                var partial = Path.Combine(stage, "data.part"); File.WriteAllText(partial, "未完了のダミーデータ");
                Assert.Single(store.Recover().Issues);
                Assert.Equal("未完了のダミーデータ", File.ReadAllText(partial));
                Assert.Empty(store.ListReceipts());
            }
        }

        [Fact]
        public void Changed_original_is_detected_and_never_overwritten_with_a_later_copy()
        {
            using (var t = new TempDir())
            {
                var store = new LocalDocumentStore(Root(t)); var source = Source(t); var receipt = store.Receive(source, Guid.NewGuid(), Now);
                var original = store.OriginalPath(receipt.Id); File.WriteAllText(original, "手動で変更された内容");
                Assert.Throws<InvalidDataException>(() => store.OriginalPath(receipt.Id));
                Assert.Throws<InvalidDataException>(() => store.Receive(source, Guid.NewGuid(), Now));
                Assert.Equal("手動で変更された内容", File.ReadAllText(original));
                Assert.NotEmpty(store.Recover().Issues);
                Assert.Equal("ダミー原本", File.ReadAllText(source));
            }
        }

        [Fact]
        public void Hand_edited_markdown_is_protected_while_canonical_assignment_remains_recoverable()
        {
            using (var t = new TempDir())
            {
                var store = new LocalDocumentStore(Root(t)); var receipt = store.Receive(Source(t), Guid.NewGuid(), Now); var project = Project(t);
                store.Assign(receipt.Id, project, "技術", "初回", Now);
                var md = Path.Combine(store.EnsureProjectDirectory(project), "資料一覧.md"); File.WriteAllText(md, "本人の追記を残す");
                Assert.Throws<InvalidDataException>(() => store.Assign(receipt.Id, project, "見積", "訂正", Now.AddMinutes(1)));
                Assert.Equal("本人の追記を残す", File.ReadAllText(md));
                Assert.Equal("見積", store.ListAssignments().Single().Category);
                Assert.NotEmpty(store.Recover().Issues);
                Assert.Equal("本人の追記を残す", File.ReadAllText(md));
            }
        }

        [Fact]
        public void Existing_user_directory_is_not_adopted_and_metadata_traversal_is_rejected()
        {
            using (var t = new TempDir())
            {
                var original = Source(t);
                Assert.Throws<InvalidDataException>(() => new LocalDocumentStore(t.Path));
                Assert.Equal("ダミー原本", File.ReadAllText(original));
                var store = new LocalDocumentStore(Root(t)); var receipt = store.Receive(original, Guid.NewGuid(), Now);
                Tamper<DocumentReceipt>(ReceiptFile(t, receipt.Id), r => r.StoredName = "../../DUMMY-001.txt");
                Assert.Throws<InvalidDataException>(() => store.OriginalPath(receipt.Id));
                Assert.Equal("ダミー原本", File.ReadAllText(original));
            }
        }

        [Fact]
        public void Future_record_version_is_rejected_without_changing_original()
        {
            using (var t = new TempDir())
            {
                var store = new LocalDocumentStore(Root(t)); var receipt = store.Receive(Source(t), Guid.NewGuid(), Now);
                var original = store.OriginalPath(receipt.Id);
                Tamper<DocumentReceipt>(ReceiptFile(t, receipt.Id), r => r.Version = 99);
                Assert.Throws<InvalidDataException>(() => store.ListReceipts());
                Assert.Equal("ダミー原本", File.ReadAllText(original));
                Assert.NotEmpty(store.Recover().Issues);
            }
        }

        [Fact]
        public void Project_folder_is_stable_after_rename_and_missing_index_can_be_recovered()
        {
            using (var t = new TempDir())
            {
                var store = new LocalDocumentStore(Root(t)); var project = Project(t); var folder = store.EnsureProjectDirectory(project);
                File.Delete(Path.Combine(Root(t), "案件索引", project.Id.ToString("N") + ".json"));
                using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
                {
                    db.UpdateSalesProject(project.Id, project.Revision, "改名した案件", "", "", false, Now.AddDays(1));
                    Assert.Equal(folder, store.EnsureProjectDirectory(db.GetSalesProject(project.Id)!));
                }
                Assert.Single(Directory.GetDirectories(Path.Combine(Root(t), "営業案件")));
            }
        }

        [Fact]
        public void Moving_entire_store_keeps_relative_original_and_project_links_valid()
        {
            using (var t = new TempDir())
            {
                var store = new LocalDocumentStore(Root(t)); var receipt = store.Receive(Source(t), Guid.NewGuid(), Now); var project = Project(t);
                store.Assign(receipt.Id, project, "技術", "", Now);
                var moved = Path.Combine(t.Path, "moved"); Directory.Move(Root(t), moved);
                var reopened = new LocalDocumentStore(moved);
                Assert.Equal("ダミー原本", File.ReadAllText(reopened.OriginalPath(receipt.Id)));
                Assert.Empty(reopened.Recover().Issues);
                Assert.True(Directory.Exists(reopened.EnsureProjectDirectory(project)));
            }
        }

        [Fact]
        public void Store_lock_prevents_concurrent_operations_and_internal_files_cannot_be_reimported()
        {
            using (var t = new TempDir())
            {
                var store = new LocalDocumentStore(Root(t)); var receipt = store.Receive(Source(t), Guid.NewGuid(), Now);
                Assert.Throws<InvalidOperationException>(() => store.Receive(store.OriginalPath(receipt.Id), Guid.NewGuid(), Now));
                using (var guard = new FileStream(Path.Combine(Root(t), "保管.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    Assert.ThrowsAny<IOException>(() => store.ListReceipts());
                Assert.Single(store.ListReceipts());
            }
        }

        [Fact]
        public void Same_content_received_again_is_unclassified_until_explicitly_linked_and_views_avoid_duplicate_rows()
        {
            using (var t = new TempDir())
            {
                var store = new LocalDocumentStore(Root(t)); var source = Source(t); var project = Project(t);
                var first = store.Receive(source, Guid.NewGuid(), Now);
                store.Assign(first.Id, project, "技術", "初回", Now);
                var later = store.Receive(source, Guid.NewGuid(), Now.AddDays(1));
                Assert.DoesNotContain(store.ListAssignments(), a => a.ReceiptId == later.Id);
                store.Assign(later.Id, project, "技術", "再受領を確認", Now.AddDays(1));
                Assert.Equal(2, store.ListAssignments().Count);
                var directory = store.EnsureProjectDirectory(project);
                Assert.Single(Regex.Matches(File.ReadAllText(Path.Combine(directory, "資料一覧.md")), @"\[原本\]"));
                Assert.Contains(later.Id, File.ReadAllText(Path.Combine(directory, "案件経過ログ.md")));
                store.Unassign(first.Id, project, "初回の関連だけ解除", Now.AddDays(2));
                Assert.Equal(later.Id, store.ListAssignments().Single().ReceiptId);
                Assert.Contains("[原本]", File.ReadAllText(Path.Combine(directory, "資料一覧.md")));
            }
        }
    }
}
