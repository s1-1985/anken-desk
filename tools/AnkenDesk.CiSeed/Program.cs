using System;
using System.IO;
using System.Linq;
using AnkenDesk.Core;

namespace AnkenDesk.CiSeed
{
    /// <summary>
    /// 自動確認用のダミーデータを作る（WINDOWS_CI.md）。実在の取引先名・品番・単価は使わない。
    /// 使い方: AnkenDesk.CiSeed &lt;データフォルダ&gt; &lt;保存先フォルダ&gt;
    /// データフォルダに anken.db を作り、アプリを --data-dir で起動できるようにする。
    /// </summary>
    internal static class Program
    {
        private static int Main(string[] args)
        {
            if (args.Length != 2) { Console.Error.WriteLine("使い方: AnkenDesk.CiSeed <データフォルダ> <保存先フォルダ>"); return 2; }
            var data = Path.GetFullPath(args[0]);
            var workspace = Path.GetFullPath(args[1]);
            if (File.Exists(Path.Combine(data, "anken.db"))) { Console.Error.WriteLine("既にデータがあります: " + data); return 2; }
            Directory.CreateDirectory(data);
            Directory.CreateDirectory(workspace);

            var now = DateTimeOffset.Now;
            var today = DateTime.Today;
            using (var db = new AnkenDb(Path.Combine(data, "anken.db")))
            {
                db.SetSetting("workspace_root", workspace);

                var customerA = db.AddCustomer("ダミー得意先A");
                var customerB = db.AddCustomer("ダミー得意先B");
                var clientA = db.AddClient("ダミー得意先A・量産", customerA.Id);
                var clientB = db.AddClient("ダミー得意先B・試作", customerB.Id);
                var supplier1 = db.AddSupplier("ダミー調達先1", "調達1", "supplier1@example.invalid", "");
                var supplier2 = db.AddSupplier("ダミー調達先2", "調達2", "supplier2@example.invalid", "");

                var projectA = db.AddSalesProject("ダミー案件A 筐体の見直し", "技術", "ダミーの目的", customerA.Id, null, today.AddDays(3), now);
                var projectB = db.AddSalesProject("ダミー案件B 期限切れの確認用", "営業", "", customerB.Id, null, today.AddDays(-1), now);
                db.AddSalesProject("ダミー案件C 期限なし", "技術", "", customerA.Id, null, null, now);
                db.SetProjectPinned(projectA.Id, true);
                db.AddProjectPart(projectA.Id, "DUMMY-PART", "ダミーの見積未登録品", now);

                // 回答期限が「期限超過・本日・3日以内・先」になる見積を、調達先付きで作る
                var offsets = new[] { -2, 0, 2, 10, 20 };
                for (var i = 0; i < offsets.Length; i++)
                {
                    var input = new AnkenInput
                    {
                        ClientId = i % 2 == 0 ? clientA.Id : clientB.Id,
                        RequestDate = today.AddDays(-7),
                        PartNumber = "DUMMY-" + (i + 1).ToString("000"),
                        PartName = "ダミー部品" + (i + 1),
                        ReplyDueDate = today.AddDays(offsets[i]),
                    };
                    var anken = db.InsertAnken(input, "dummy-" + (i + 1).ToString("000"), i % 2 == 0 ? projectA.Id : projectB.Id);
                    db.AddSupplierToAnken(anken.Id, supplier1.Id);
                    if (i % 2 == 0) db.AddSupplierToAnken(anken.Id, supplier2.Id);
                    if (i == 0)
                    {
                        var requested = db.ListAnkenSuppliers(anken.Id).Single(s => s.SupplierId == supplier1.Id);
                        requested.SentAt = today.AddDays(-5);
                        db.SaveSupplierAnswer(requested, Array.Empty<Quote>());
                    }
                }

                // 共通知識ライブラリ：期限切れ・30日以内・無期限の3件と、2つ目の版
                db.AddKnowledge(new KnowledgeInput { Category = "規格", Title = "ダミー規格の旧版", Body = "ダミーの本文", Source = "ダミー資料", ValidUntil = today.AddDays(-3) }, now);
                db.AddKnowledge(new KnowledgeInput { Category = "社内規定", Title = "ダミー規定の改訂予定", Body = "ダミーの本文", Source = "ダミー資料", ValidUntil = today.AddDays(10) }, now);
                var knowledge = db.AddKnowledge(new KnowledgeInput { Category = "材料", Title = "ダミー材料の特性", Body = "ダミーの本文（版1）", Source = "ダミー資料" }, now);
                db.ReviseKnowledge(knowledge.Id, 1, new KnowledgeInput { Category = "材料", Title = "ダミー材料の特性", Body = "ダミーの本文（版2）", Source = "ダミー資料", Reason = "ダミーの改訂理由" }, now);

                // 確認事項（DECISIONS 12の非AI部分）：期限超過・本日・期限なしの未回答と、回答済み・不要。案件Bにも期限超過を1件
                db.AddProjectQuestion(projectA.Id, new ProjectQuestionInput { Question = "ダミーの年間数量を確かめる", AskTo = "ダミー購買課", DueDate = today.AddDays(-2) }, now);
                db.AddProjectQuestion(projectA.Id, new ProjectQuestionInput { Question = "ダミーの表面処理の指定", AskTo = "ダミー技術課", DueDate = today }, now);
                db.AddProjectQuestion(projectA.Id, new ProjectQuestionInput { Question = "ダミーの梱包仕様（期限なし）" }, now);
                var answeredQuestion = db.AddProjectQuestion(projectA.Id, new ProjectQuestionInput { Question = "ダミーの納入場所", AskTo = "ダミー購買課", DueDate = today.AddDays(-5) }, now);
                db.UpdateProjectQuestion(answeredQuestion.Id, answeredQuestion.Revision, new ProjectQuestionInput
                    { Question = "ダミーの納入場所", AskTo = "ダミー購買課", DueDate = today.AddDays(-5), Answer = "ダミー工場へ納入", AnsweredOn = today.AddDays(-6), State = ProjectQuestionState.Answered }, now);
                var droppedQuestion = db.AddProjectQuestion(projectA.Id, new ProjectQuestionInput { Question = "ダミーの旧仕様の確認" }, now);
                db.UpdateProjectQuestion(droppedQuestion.Id, droppedQuestion.Revision, new ProjectQuestionInput
                    { Question = "ダミーの旧仕様の確認", Answer = "仕様変更で不要", State = ProjectQuestionState.Dropped }, now);
                db.AddProjectQuestion(projectB.Id, new ProjectQuestionInput { Question = "ダミーの試作数", AskTo = "ダミー開発課", DueDate = today.AddDays(-1) }, now);

                // 自由相談（DECISIONS 22）：1件は案件Aに紐付け、1件は未紐付けのまま
                var store = new LocalDocumentStore(Path.Combine(workspace, "_案件デスク資料"));
                var linked = new ManualAiExchange("ダミーの自由相談（案件に紐付け済み）", "ダミーの参考情報", now.AddMinutes(-30));
                store.SaveFreeConsultation(linked, "ダミーの回答", true, now.AddMinutes(-20));
                store.LinkFreeConsultation(linked.RequestId.ToString("N"), projectA, true);
                store.SaveFreeConsultation(new ManualAiExchange("ダミーの自由相談（未紐付け）", "", now.AddMinutes(-10)), "ダミーの回答", true, now.AddMinutes(-5));
            }
            Console.WriteLine("ダミーデータを作った: " + data);
            return 0;
        }
    }
}
