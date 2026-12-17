using System;
using System.IO;
using System.Linq;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>フォルダの点検（DECISIONS 18、FOLDER_AUDIT.md）。データはすべてダミー。</summary>
    public sealed class FolderAuditTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.FromHours(9));

        private sealed class Fixture : IDisposable
        {
            public TempDir Temp { get; } = new TempDir();
            public string Root => Temp.Path;
            public AnkenRecord A { get; } = new AnkenRecord { Id = 1, ClientName = "ダミー客先", PartNumber = "DUMMY-001", FolderPath = Path.Combine("ダミー客先　試作", "20261201　DUMMY-001") };
            public AnkenRecord B { get; } = new AnkenRecord { Id = 2, ClientName = "ダミー客先", PartNumber = "DUMMY-002", FolderPath = Path.Combine("ダミー客先　試作", "20261202　DUMMY-002") };
            public Fixture()
            {
                foreach (var a in new[] { A, B })
                    foreach (var sub in FolderNames.Subfolders) Directory.CreateDirectory(Path.Combine(Root, a.FolderPath, sub));
            }
            public string Write(AnkenRecord a, string relative, string text = "ダミー")
            {
                var path = Path.Combine(Root, a.FolderPath, relative);
                File.WriteAllText(path, text);
                File.SetLastWriteTimeUtc(path, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(text.Length));
                return path;
            }
            public FolderAuditResult Scan(FolderAuditSnapshot? previous = null) => FolderAudit.Scan(Root, new[] { A, B }, previous, Now);
            public void Dispose() => Temp.Dispose();
        }

        [Fact]
        public void First_scan_has_no_baseline_and_lists_files_directly_in_the_quote_folder()
        {
            using (var f = new Fixture())
            {
                f.Write(f.A, Path.Combine(FolderNames.Subfolders[1], "20261201　図面.pdf"));
                f.Write(f.A, "20261203　打合せ議事録.docx");
                f.Write(f.A, "~$一時.docx");
                f.Write(f.B, "メモ.txt");
                var result = f.Scan();
                Assert.False(result.HadBaseline);
                Assert.Empty(result.Changes);
                Assert.Equal(3, result.Current.Files.Count); // Officeの一時ファイルは数えない
                var misplaced = result.Misplaced.OrderBy(m => m.AnkenId).ToList();
                Assert.Equal(2, misplaced.Count);
                Assert.Equal(FolderNames.Subfolders[12], misplaced[0].SuggestedFolder); // 13.議事録
                Assert.Contains("議事録", misplaced[0].SuggestionReason);
                Assert.Equal("", misplaced[1].SuggestedFolder); // 推せないものは空のまま
            }
        }

        [Fact]
        public void Changes_since_the_baseline_are_reported_with_moves_paired_by_size_and_time()
        {
            using (var f = new Fixture())
            {
                var keep = f.Write(f.A, Path.Combine(FolderNames.Subfolders[0], "残る.txt"), "残る");
                var moved = f.Write(f.A, Path.Combine(FolderNames.Subfolders[14], "動かす.txt"), "動かす中身");
                var deleted = f.Write(f.B, Path.Combine(FolderNames.Subfolders[5], "消す.xlsx"), "消すファイル");
                var edited = f.Write(f.B, Path.Combine(FolderNames.Subfolders[6], "直す.xlsx"), "直す前");
                var baseline = f.Scan().Current;

                File.Move(moved, Path.Combine(f.Root, f.A.FolderPath, FolderNames.Subfolders[1], "名前を変えた.txt"));
                File.Delete(deleted);
                f.Write(f.B, Path.Combine(FolderNames.Subfolders[6], "直す.xlsx"), "直したあとの中身");
                f.Write(f.B, Path.Combine(FolderNames.Subfolders[12], "新しい.docx"), "新しく置いたファイル");

                var result = f.Scan(baseline);
                Assert.True(result.HadBaseline);
                var byKind = result.Changes.ToLookup(c => c.Kind);
                var move = Assert.Single(byKind[FolderChangeKind.Moved]);
                Assert.EndsWith("動かす.txt", move.OldPath);
                Assert.EndsWith("名前を変えた.txt", move.NewPath);
                Assert.EndsWith("消す.xlsx", Assert.Single(byKind[FolderChangeKind.Removed]).OldPath);
                Assert.EndsWith("直す.xlsx", Assert.Single(byKind[FolderChangeKind.Modified]).NewPath);
                var added = Assert.Single(byKind[FolderChangeKind.Added]);
                Assert.EndsWith("新しい.docx", added.NewPath);
                Assert.Equal(2, added.AnkenId);
                Assert.Equal(4, result.Changes.Count); // 変わっていない「残る.txt」は出ない
                Assert.True(File.Exists(keep));
            }
        }

        [Fact]
        public void Baseline_from_another_workspace_is_not_compared_and_snapshots_round_trip()
        {
            using (var f = new Fixture())
            {
                f.Write(f.A, "置いた.txt");
                var snapshot = f.Scan().Current;
                var path = Path.Combine(f.Root, "_audit", "folder-audit.json");
                FolderAudit.Save(path, snapshot);
                FolderAudit.Save(path, snapshot); // 置き換えでも書ける
                var loaded = FolderAudit.Load(path)!;
                Assert.Equal(snapshot.Files.Single().Path, loaded.Files.Single().Path);
                Assert.Empty(f.Scan(loaded).Changes);

                loaded.WorkspaceRoot = Path.Combine(f.Root, "別の場所");
                Assert.False(f.Scan(loaded).HadBaseline);
                File.WriteAllText(path, "壊れた控え");
                Assert.Null(FolderAudit.Load(path));
            }
        }

        [Fact]
        public void Moving_a_misplaced_file_never_overwrites_and_refuses_stale_scans()
        {
            using (var f = new Fixture())
            {
                var target = FolderNames.Subfolders[12];
                f.Write(f.A, Path.Combine(target, "議事録.docx"), "先にあった");
                f.Write(f.A, "議事録.docx", "直下に置いた");
                var result = f.Scan();
                var file = result.Misplaced.Single();

                Assert.Throws<ArgumentException>(() => FolderAudit.MoveMisplaced(f.Root, f.A, file, "存在しないフォルダ"));
                Assert.Throws<InvalidOperationException>(() => FolderAudit.MoveMisplaced(f.Root, f.B, file, target));

                var destination = FolderAudit.MoveMisplaced(f.Root, f.A, file, target);
                Assert.Equal("議事録 (2).docx", Path.GetFileName(destination));
                Assert.Equal("先にあった", File.ReadAllText(Path.Combine(f.Root, f.A.FolderPath, target, "議事録.docx")));
                Assert.Equal("直下に置いた", File.ReadAllText(destination));
                Assert.True(FolderAudit.ReplacePath(result.Current, f.Root, file.FullPath, destination));
                Assert.Empty(f.Scan(result.Current).Changes);

                // 点検のあとで変わったファイルは移さない
                f.Write(f.A, "あとで直す.txt", "版1");
                var stale = f.Scan().Misplaced.Single();
                f.Write(f.A, "あとで直す.txt", "版2の中身");
                Assert.Throws<InvalidOperationException>(() => FolderAudit.MoveMisplaced(f.Root, f.A, stale, target));
                Assert.True(File.Exists(stale.FullPath));
            }
        }

        [Fact]
        public void Missing_folders_are_listed_and_suggestions_follow_the_fixed_hints()
        {
            using (var f = new Fixture())
            {
                var gone = new AnkenRecord { Id = 3, FolderPath = Path.Combine("ダミー客先　試作", "20261203　DUMMY-003") };
                var result = FolderAudit.Scan(f.Root, new[] { f.A, gone }, null, Now);
                Assert.Equal(new long[] { 3 }, result.MissingFolderAnkenIds);
                Assert.Equal(FolderNames.Subfolders[2], FolderAudit.Suggest("図面要求確認シート.xlsx").Folder);
                Assert.Equal(FolderNames.Subfolders[1], FolderAudit.Suggest("DUMMY.step").Folder);
                Assert.Equal(FolderNames.Subfolders[3], FolderAudit.Suggest("20261201　見積依頼.xlsx").Folder);
                Assert.Equal(FolderNames.Subfolders[10], FolderAudit.Suggest("社内手配書.pdf").Folder);
                Assert.Equal(FolderNames.Subfolders[9], FolderAudit.Suggest("手配書.pdf").Folder);
                Assert.Equal("", FolderAudit.Suggest("写真.jpg").Folder);
            }
        }

        [Fact]
        public void Case_only_renames_are_reported_as_moves()
        {
            var before = new FolderAuditSnapshot { WorkspaceRoot = "w" };
            before.Files.Add(new FolderAuditFile { Path = Path.Combine("a", "drawing.pdf"), Size = 10, WriteTicks = 5, AnkenId = 1 });
            var after = new FolderAuditSnapshot { WorkspaceRoot = "w" };
            after.Files.Add(new FolderAuditFile { Path = Path.Combine("a", "Drawing.pdf"), Size = 10, WriteTicks = 5, AnkenId = 1 });
            var change = Assert.Single(FolderAudit.Diff(before, after));
            Assert.Equal(FolderChangeKind.Moved, change.Kind);
            Assert.Equal(Path.Combine("a", "drawing.pdf"), change.OldPath);
            Assert.Equal(Path.Combine("a", "Drawing.pdf"), change.NewPath);
        }

        [Fact]
        public void A_link_above_the_quote_folder_is_skipped_and_not_scanned()
        {
            using (var f = new Fixture())
            using (var outside = new TempDir())
            {
                // Work space直下の得意先フォルダがリンクで、その先の普通のフォルダが登録されている
                var target = Path.Combine(outside.Path, "20261209　DUMMY-009");
                Directory.CreateDirectory(target);
                File.WriteAllText(Path.Combine(target, "外のファイル.pdf"), "ダミー");
                var link = Path.Combine(f.Root, "ダミー客先　リンク");
                try { Directory.CreateSymbolicLink(link, outside.Path); }
                catch (Exception e) when (e is UnauthorizedAccessException || e is IOException) { return; } // リンクを作れない環境では確かめない
                var linked = new AnkenRecord { Id = 9, FolderPath = Path.Combine("ダミー客先　リンク", "20261209　DUMMY-009") };
                var result = FolderAudit.Scan(f.Root, new[] { f.A, linked }, null, Now);
                Assert.DoesNotContain(result.Current.Files, x => x.AnkenId == 9);
                Assert.Contains("ダミー客先　リンク", result.SkippedLinks);
            }
        }

        [Fact]
        public void A_workspace_at_the_top_of_a_drive_still_finds_registered_folders()
        {
            using (var f = new Fixture())
            {
                f.Write(f.A, "直下のファイル.pdf");
                var top = Path.GetPathRoot(f.Root)!;
                var relative = Path.Combine(f.Root.Substring(top.Length), f.A.FolderPath);
                var anken = new AnkenRecord { Id = 1, FolderPath = relative };
                var result = FolderAudit.Scan(top, new[] { anken }, null, Now);
                Assert.Empty(result.MissingFolderAnkenIds);
                Assert.Contains(result.Current.Files, x => x.Path.EndsWith("直下のファイル.pdf", StringComparison.Ordinal) && !Path.IsPathRooted(x.Path));
                Assert.Single(result.Misplaced);
            }
        }
    }
}
