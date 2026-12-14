using System;
using System.IO;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    public sealed class WorkspacePathLimitTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.FromHours(9));
        private const string LongName = "ダミー案件名がとても長い場合の確認用ダミー案件名その二十五字以上";

        /// <summary>保存ルートを、ちょうど指定の字数にする。</summary>
        private static string RootOfLength(string baseDir, int length)
        {
            var padding = length - baseDir.Length - 1;
            Assert.True(padding > 0, "一時フォルダが深すぎてテストできない: " + baseDir);
            var root = Path.Combine(baseDir, new string('w', padding));
            Assert.Equal(length, WorkspacePathLimit.Measure(root));
            return root;
        }

        [Fact]
        public void Limit_matches_the_folder_layout()
        {
            Assert.Equal(71, WorkspacePathLimit.MaxProjectRelativeLength);
            Assert.Equal(89, WorkspacePathLimit.MaxWorkspaceRootLength);
        }

        [Fact]
        public void Root_at_the_limit_can_hold_the_longest_project_folder()
        {
            using (var temp = new TempDir())
            using (var db = new AnkenDb(Path.Combine(temp.Path, "app", "anken.db")))
            {
                var root = RootOfLength(temp.Path, WorkspacePathLimit.MaxWorkspaceRootLength);
                Assert.Null(WorkspacePathLimit.Check(root));
                Assert.Null(WorkspacePathLimit.Check(root + Path.DirectorySeparatorChar));
                var store = new LocalDocumentStore(Path.Combine(root, WorkspacePathLimit.DocumentFolderName));
                var project = db.AddSalesProject(LongName, "技術", "", Now);
                var directory = store.EnsureProjectDirectory(project);
                Assert.True(Directory.Exists(directory));
                Assert.Equal(WorkspacePathLimit.MaxProjectDirectoryLength, directory.Length);
            }
        }

        [Fact]
        public void Root_one_past_the_limit_is_refused_before_a_project_fails()
        {
            using (var temp = new TempDir())
            using (var db = new AnkenDb(Path.Combine(temp.Path, "app", "anken.db")))
            {
                var root = RootOfLength(temp.Path, WorkspacePathLimit.MaxWorkspaceRootLength + 1);
                var message = WorkspacePathLimit.Check(root);
                Assert.NotNull(message);
                Assert.Contains("深すぎ", message);
                Assert.Contains((WorkspacePathLimit.MaxWorkspaceRootLength + 1) + "字", message);
                // 先に止めなかった場合は、ここで初めて失敗していた。
                var store = new LocalDocumentStore(Path.Combine(root, WorkspacePathLimit.DocumentFolderName));
                var project = db.AddSalesProject(LongName, "技術", "", Now);
                Assert.Throws<InvalidDataException>(() => store.EnsureProjectDirectory(project));
            }
        }

        [Fact]
        public void Empty_root_is_rejected()
        {
            Assert.Throws<ArgumentException>(() => WorkspacePathLimit.Check(" "));
        }

        [Fact]
        public void Restore_into_a_too_deep_parent_is_refused_before_copying()
        {
            using (var temp = new TempDir())
            {
                var workspace = Directory.CreateDirectory(Path.Combine(temp.Path, "work")).FullName;
                using (var db = new AnkenDb(Path.Combine(temp.Path, "app", "anken.db"))) db.SetSetting("workspace_root", workspace);
                var backups = Directory.CreateDirectory(Path.Combine(temp.Path, "b")).FullName;
                var package = WorkspaceBackup.Create(Path.Combine(temp.Path, "app", "anken.db"), workspace, Path.Combine(temp.Path, "stage"), backups, Now);

                // parent\name\workspace がちょうど1字はみ出す場所
                var name = "copy";
                var parentLength = WorkspacePathLimit.MaxWorkspaceRootLength + 1 - ("\\" + name + "\\workspace").Length;
                var parent = Directory.CreateDirectory(RootOfLength(temp.Path, parentLength)).FullName;
                var ex = Assert.Throws<ArgumentException>(() => WorkspaceBackup.Restore(package, parent, name));
                Assert.Contains("深すぎ", ex.Message);
                Assert.False(Directory.Exists(Path.Combine(parent, name)));
                Assert.Empty(Directory.GetDirectories(parent));

                // 1字浅い場所なら復元できる
                var okParent = Directory.CreateDirectory(RootOfLength(temp.Path, parentLength - 1)).FullName;
                var result = WorkspaceBackup.Restore(package, okParent, name);
                Assert.Null(WorkspacePathLimit.Check(result.Workspace));
            }
        }
    }
}
