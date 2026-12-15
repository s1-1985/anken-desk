using System;
using System.IO;
using System.Linq;
using AnkenDesk.Core;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>原価内訳の保存（schema 14）とExcel出力。ダミーデータのみ。</summary>
    public sealed class CostScenarioTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.FromHours(9));

        private static CostEstimate Est(string partNumber, double rate)
        {
            var e = CostEstimate.CreateEmpty(new DateTime(2026, 1, 1));
            e.PartNumber = partNumber;
            e.PartName = "ダミー品";
            e.Material.MaterialName = "ダミー材";
            e.Material.InputWeightG = 1000;
            e.Material.BasePricePerKg = 100;
            e.Processes[0].ProcessName = "加工A";
            e.Processes[0].HourlyRate = rate;
            e.Processes[0].YieldPerHour = 36;
            e.Adjustments.SgaRatePercent = 20;
            return e;
        }

        [Fact]
        public void 新旧比較を保存し上書きし削除する()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var project = db.AddSalesProject("ダミー案件", "見積依頼", "", Now);
                var saved = db.AddCostScenario(CostScenarioKinds.Compare, " ダミー比較 ", "メモ", CostScenarioData.ForCompare(Est("DUMMY-OLD", 3600), Est("DUMMY-NEW", 4000)), project.Id, null, Now);
                Assert.Equal("ダミー比較", saved.Name);
                Assert.Equal("DUMMY-NEW", saved.PartNumber);
                Assert.Equal(project.Id, saved.ProjectId);
                Assert.Equal(1, saved.Revision);
                Assert.Equal(4000, saved.Data.NewEstimate!.Processes[0].HourlyRate);
                Assert.Equal(CostCalculator.Calculate(Est("DUMMY-NEW", 4000)).GrandTotalUnitPrice, CostCalculator.Calculate(saved.Data.NewEstimate).GrandTotalUnitPrice);

                var data = saved.Data;
                data.NewEstimate!.Processes[0].HourlyRate = 4200;
                var updated = db.UpdateCostScenario(saved.Id, saved.Revision, "ダミー比較2", "", data, null, null, Now.AddHours(1));
                Assert.Equal(2, updated.Revision);
                Assert.Equal(4200, updated.Data.NewEstimate!.Processes[0].HourlyRate);
                Assert.Null(updated.ProjectId);

                // 古い版での上書き・削除は拒否する
                Assert.Throws<InvalidOperationException>(() => db.UpdateCostScenario(saved.Id, saved.Revision, "x", "", data, null, null, Now));
                Assert.Throws<InvalidOperationException>(() => db.DeleteCostScenario(saved.Id, saved.Revision));

                Assert.Single(db.ListCostScenarios(CostScenarioKinds.Compare));
                Assert.Empty(db.ListCostScenarios(CostScenarioKinds.Batch));
                db.DeleteCostScenario(updated.Id, updated.Revision);
                Assert.Null(db.GetCostScenario(saved.Id));
            }
        }

        [Fact]
        public void 種類ごとに必要なものが無ければ保存しない()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                Assert.Throws<InvalidOperationException>(() => db.AddCostScenario(CostScenarioKinds.Compare, "x", "", new CostScenarioData { NewEstimate = Est("A", 1) }, null, null, Now));
                Assert.Throws<InvalidOperationException>(() => db.AddCostScenario(CostScenarioKinds.MultiLot, "x", "", CostScenarioData.ForMultiLot(Est("A", 1), new CostLotPattern[0]), null, null, Now));
                Assert.Throws<InvalidOperationException>(() => db.AddCostScenario(CostScenarioKinds.Batch, "x", "", CostScenarioData.ForBatch(new CostBatchPart[0], null), null, null, Now));
                Assert.Throws<ArgumentException>(() => db.AddCostScenario("other", "x", "", CostScenarioData.ForCompare(Est("A", 1), Est("A", 1)), null, null, Now));
                Assert.Throws<ArgumentException>(() => db.AddCostScenario(CostScenarioKinds.Compare, " ", "", CostScenarioData.ForCompare(Est("A", 1), Est("A", 1)), null, null, Now));
                Assert.Throws<InvalidOperationException>(() => db.AddCostScenario(CostScenarioKinds.Compare, "x", "", CostScenarioData.ForCompare(Est("A", 1), Est("A", 1)), Guid.NewGuid(), null, Now));
                Assert.Throws<InvalidOperationException>(() => db.AddCostScenario(CostScenarioKinds.Compare, "x", "", CostScenarioData.ForCompare(Est("A", 1), Est("A", 1)), null, 999, Now));
                Assert.Empty(db.ListCostScenarios());
            }
        }

        [Fact]
        public void 複数Lotと複数品番を保存し検索する()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var baseEst = Est("DUMMY-LOT", 3600);
                var lots = new[] { CostCalculator.CreatePatternFromEstimate(baseEst, "小", 100), CostCalculator.CreatePatternFromEstimate(baseEst, "大", 5000) };
                var ml = db.AddCostScenario(CostScenarioKinds.MultiLot, "Lot", "", CostScenarioData.ForMultiLot(baseEst, lots), null, null, Now);
                Assert.Equal("DUMMY-LOT", ml.PartNumber);
                Assert.Equal("2Lot", ml.Data.SubInfo(ml.Kind));
                Assert.Equal(3600, ml.Data.QuantityPatterns![1].ProcessRates[1].HourlyRate);

                var parts = new[] { new CostBatchPart { Id = "a", Estimate = Est("", 1) }, new CostBatchPart { Id = "b", Estimate = Est("DUMMY-B2", 1), OldUnitPrice = 50 } };
                var batch = db.AddCostScenario(CostScenarioKinds.Batch, "一斉改定", "", CostScenarioData.ForBatch(parts, "ダミー調達先群"), null, null, Now.AddMinutes(1));
                Assert.Equal("DUMMY-B2", batch.PartNumber);
                Assert.Equal("2品番 / ダミー調達先群", batch.Data.SubInfo(batch.Kind));
                Assert.Equal(50, db.GetCostScenario(batch.Id)!.Data.BatchParts![1].OldUnitPrice);

                var all = db.ListCostScenarios();
                Assert.Equal(new[] { batch.Id, ml.Id }, all.Select(s => s.Id).ToArray()); // 新しい順
                Assert.True(all[0].Matches("dummy-b2"));
                Assert.True(all[0].Matches("調達先群"));
                Assert.False(all[0].Matches("DUMMY-LOT"));
                Assert.True(all[1].Matches(" "));
            }
        }

        [Fact]
        public void 営業案件の原価内訳は案件と案件の見積のひも付けで集める()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var client = db.AddClient("ダミー得意先");
                var project = db.AddSalesProject("ダミー案件", "見積依頼", "", Now);
                var other = db.AddSalesProject("ダミー別案件", "見積依頼", "", Now);
                var child = db.AddSalesProject("ダミー中の案件", "価格", "", null, project.Id, null, Now);
                var input = new AnkenInput { ClientId = client.Id, RequestDate = new DateTime(2026, 12, 1), PartNumber = "DUMMY-001", ReplyDueDate = new DateTime(2026, 12, 10) };
                input.Quantities.Add(new QuantityPattern { Kind = "量産", Quantity = 100, Unit = "個" });
                var quote = db.InsertAnken(input, "dummy-001", project.Id);
                var compare = CostScenarioData.ForCompare(Est("DUMMY-001", 3600), Est("DUMMY-001", 4000));

                var direct = db.AddCostScenario(CostScenarioKinds.Compare, "案件に直接", "", compare, project.Id, null, Now);
                var viaQuote = db.AddCostScenario(CostScenarioKinds.Compare, "見積から", "", compare, null, quote.Id, Now.AddMinutes(1));
                db.AddCostScenario(CostScenarioKinds.Compare, "別の案件", "", compare, other.Id, null, Now);
                db.AddCostScenario(CostScenarioKinds.Compare, "中の案件", "", compare, child.Id, null, Now);
                db.AddCostScenario(CostScenarioKinds.Compare, "ひも付けなし", "", compare, null, null, Now);

                // 新しい順。別の案件・中の案件・ひも付けなしは含めない。
                Assert.Equal(new[] { viaQuote.Id, direct.Id }, db.ListCostScenariosForProject(project.Id).Select(s => s.Id));
                Assert.Equal(new[] { "中の案件" }, db.ListCostScenariosForProject(child.Id).Select(s => s.Name));
                Assert.Empty(db.ListCostScenariosForProject(Guid.NewGuid()));

                // 見積（品番）ごと：その見積にひも付けたものだけ。案件に直接ひも付けたもの・別の見積のものは含めない。
                input.PartNumber = "DUMMY-002";
                var otherQuote = db.InsertAnken(input, "dummy-002", null);
                var onOther = db.AddCostScenario(CostScenarioKinds.MultiLot, "別の見積", "", CostScenarioData.ForMultiLot(Est("DUMMY-002", 3600), CostMultiLot.SeedPatterns()), null, otherQuote.Id, Now);
                Assert.Equal(new[] { viaQuote.Id }, db.ListCostScenariosForAnken(quote.Id).Select(s => s.Id));
                Assert.Equal(new[] { onOther.Id }, db.ListCostScenariosForAnken(otherQuote.Id).Select(s => s.Id));
                Assert.Empty(db.ListCostScenariosForAnken(quote.Id + 1000));
            }
        }

        [Fact]
        public void 開けるかどうかは種類に必要な中身で決まる()
        {
            var compare = new CostScenario { Kind = CostScenarioKinds.Compare, Data = CostScenarioData.ForCompare(Est("A", 1), Est("A", 1)) };
            Assert.True(compare.CanOpen);
            Assert.False(new CostScenario { Kind = CostScenarioKinds.Compare, Data = new CostScenarioData { NewEstimate = Est("A", 1) } }.CanOpen);
            Assert.False(new CostScenario { Kind = CostScenarioKinds.MultiLot, Data = compare.Data }.CanOpen);
            Assert.False(new CostScenario { Kind = CostScenarioKinds.Batch, Data = compare.Data }.CanOpen);
            Assert.True(new CostScenario { Kind = CostScenarioKinds.MultiLot, Data = new CostScenarioData { MultiPatternBase = Est("A", 1) } }.CanOpen);
            Assert.True(new CostScenario { Kind = CostScenarioKinds.Batch, Data = new CostScenarioData { BatchParts = new System.Collections.Generic.List<CostBatchPart>() } }.CanOpen);
            Assert.False(new CostScenario { Kind = CostScenarioKinds.Compare, Data = compare.Data, IsDamaged = true }.CanOpen);
        }

        [Fact]
        public void 壊れた保存データも一覧に出して削除できる()
        {
            using (var t = new TempDir())
            {
                var path = Path.Combine(t.Path, "a.db");
                Guid id;
                using (var db = new AnkenDb(path))
                    id = db.AddCostScenario(CostScenarioKinds.Compare, "x", "", CostScenarioData.ForCompare(Est("A", 1), Est("A", 1)), null, null, Now).Id;
                Execute(path, "UPDATE cost_scenario SET data='{壊れた' WHERE id='" + id.ToString("N") + "'");
                using (var db = new AnkenDb(path))
                {
                    var s = db.ListCostScenarios().Single();
                    Assert.True(s.IsDamaged);
                    db.DeleteCostScenario(s.Id, s.Revision);
                    Assert.Empty(db.ListCostScenarios());
                }
            }
        }

        [Fact]
        public void 版13のDBを14へ移行し控えも扱える()
        {
            using (var t = new TempDir())
            {
                var path = Path.Combine(t.Path, "app", "anken.db");
                var workspace = Directory.CreateDirectory(Path.Combine(t.Path, "work")).FullName;
                using (var db = new AnkenDb(path)) db.SetSetting("workspace_root", workspace);
                Execute(path, "DROP TABLE cost_scenario; PRAGMA user_version=13;");
                var backups = Directory.CreateDirectory(Path.Combine(t.Path, "backups")).FullName;
                var restores = Directory.CreateDirectory(Path.Combine(t.Path, "restores")).FullName;
                var package = WorkspaceBackup.Create(path, workspace, Path.Combine(t.Path, "app", "mail-staging"), backups, Now);
                Assert.Equal(13, WorkspaceBackup.Verify(package).Schema);

                using (var db = new AnkenDb(path))
                {
                    Assert.Empty(db.ListCostScenarios());
                    db.AddCostScenario(CostScenarioKinds.Compare, "x", "", CostScenarioData.ForCompare(Est("A", 1), Est("A", 1)), null, null, Now);
                }
                Assert.Equal(19L, Scalar(path, "PRAGMA user_version"));
                var package14 = WorkspaceBackup.Create(path, workspace, Path.Combine(t.Path, "app", "mail-staging"), backups, Now.AddMinutes(1));
                Assert.Equal(19, WorkspaceBackup.Verify(package14).Schema);

                var restored = WorkspaceBackup.Restore(package, restores, "r13");
                var restoredDb = Path.Combine(restored.DataDirectory, "anken.db");
                using (var db = new AnkenDb(restoredDb)) Assert.Empty(db.ListCostScenarios());
                Assert.Equal(19L, Scalar(restoredDb, "PRAGMA user_version"));
            }
        }

        [Fact]
        public void 新旧の見積書をExcelに書き出す()
        {
            using (var t = new TempDir())
            {
                var oldE = Est("DUMMY/01", 3600);
                var newE = Est("DUMMY/01", 4320);
                newE.Processes[0].ChangeReason = "ダミーの理由";
                var name = CostEstimateExcel.FileName(oldE, newE, new DateTime(2026, 12, 14));
                Assert.StartsWith("20261214　", name);
                Assert.EndsWith("　新旧見積比較.xlsx", name);
                Assert.DoesNotContain("/", name);
                Assert.Equal("20261214　見積書　新旧見積比較.xlsx", CostEstimateExcel.FileName(Est("", 1), Est(" ", 1), new DateTime(2026, 12, 14)));

                var path = Path.Combine(t.Path, name);
                CostEstimateExcel.Save(path, oldE, newE);
                using (var wb = new XLWorkbook(path))
                {
                    Assert.Equal(new[] { "新旧見積書", "旧単価明細", "新単価明細", "新旧比較サマリー" }, wb.Worksheets.Select(w => w.Name).ToArray());
                    var summary = wb.Worksheet("新旧比較サマリー");
                    Assert.Equal("御見積単価", summary.Cell(4, 1).GetString());
                    var oldPrice = CostCalculator.Round2(CostCalculator.Calculate(oldE).GrandTotalUnitPrice);
                    var newPrice = CostCalculator.Round2(CostCalculator.Calculate(newE).GrandTotalUnitPrice);
                    Assert.Equal(oldPrice, summary.Cell(4, 2).GetDouble());
                    Assert.Equal(newPrice, summary.Cell(4, 3).GetDouble());
                    var detail = wb.Worksheet("新単価明細");
                    Assert.Contains(detail.CellsUsed(), c => c.GetString() == "ダミーの理由");
                    Assert.Contains(detail.CellsUsed(), c => c.GetString() == "利管費 (25.0%)");
                }
            }
        }

        private static void Execute(string path, string sql)
        {
            using (var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
            {
                conn.Open();
                using (var cmd = conn.CreateCommand()) { cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
            }
        }

        private static object? Scalar(string path, string sql)
        {
            using (var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
            {
                conn.Open();
                using (var cmd = conn.CreateCommand()) { cmd.CommandText = sql; return cmd.ExecuteScalar(); }
            }
        }
    }
}
