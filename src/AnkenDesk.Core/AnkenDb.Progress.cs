using System;
using System.Collections.Generic;
using System.Linq;

namespace AnkenDesk.Core
{
    public sealed partial class AnkenDb
    {
        /// <summary>1つのSELECTの読取スナップショット。親・関連・回答を別接続で読み混ぜない。DB/原本の更新なし。</summary>
        public IReadOnlyList<ProjectProgress> ListProjectProgress(DateTime today)
        {
            var projects = new Dictionary<Guid, SalesProject>();
            var quotes = new Dictionary<Guid, Dictionary<long, AnkenRecord>>();
            var suppliers = new Dictionary<long, IReadOnlyList<AnkenSupplier>>();
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT p.id,p.name,p.kind,p.purpose,p.is_closed,p.revision,p.created_at,p.updated_at,"
                    + "(SELECT COUNT(*) FROM sales_project_anken x WHERE x.project_id=p.id),"
                    + "a.id,a.client_id,c.name,a.request_date,a.part_number,a.part_name,a.note,a.reply_due_date,a.folder_path,a.status,"
                    + "a.result_date,a.result_note,a.adopted_supplier_id,a.calendar_entry_id,a.result_reason,"
                    + "s.id,s.name,s.short_name,v.sent_at,v.received_at,v.extra_cost,v.relaxation,v.note,"
                    + "v.response_status,v.promised_date,v.decline_reason,v.valid_until,p.strategy,p.constraint_text,p.customer_id "
                    + "FROM sales_project p LEFT JOIN sales_project_anken l ON l.project_id=p.id "
                    + "LEFT JOIN anken a ON a.id=l.anken_id LEFT JOIN client c ON c.id=a.client_id "
                    + "LEFT JOIN anken_supplier v ON v.anken_id=a.id LEFT JOIN supplier s ON s.id=v.supplier_id "
                    + "ORDER BY p.is_closed,p.name,p.id,a.id,s.name,s.id";
                using (var r = cmd.ExecuteReader())
                    while (r.Read())
                    {
                        var projectId = Guid.Parse(r.GetString(0));
                        if (!projects.ContainsKey(projectId))
                        {
                            var project = ReadProjectBase(r); // 後ろの列は見積・調達先なので、先頭9列だけ読む
                            project.Strategy = r.GetString(36); // 末尾の2列：戦略・方針、制約・前提（相談準備で本人が選んだときだけ使う）
                            project.Constraints = r.GetString(37);
                            project.CustomerId = r.IsDBNull(38) ? (long?)null : r.GetInt64(38); // 相談準備で、同じ得意先の過去の教訓を選ぶため
                            projects.Add(projectId, project);
                            quotes.Add(projectId, new Dictionary<long, AnkenRecord>());
                        }
                        if (r.IsDBNull(9)) continue;
                        var id = r.GetInt64(9);
                        if (!quotes[projectId].ContainsKey(id))
                        {
                            quotes[projectId].Add(id, new AnkenRecord
                            {
                                Id = id, ClientId = r.GetInt64(10), ClientName = r.GetString(11),
                                RequestDate = ParseDate(r.GetString(12)), PartNumber = r.GetString(13),
                                PartName = r.GetString(14), Note = r.GetString(15), ReplyDueDate = ParseDate(r.GetString(16)),
                                FolderPath = r.GetString(17), Status = r.GetString(18),
                                ResultDate = r.IsDBNull(19) ? (DateTime?)null : ParseDate(r.GetString(19)), ResultNote = r.GetString(20),
                                AdoptedSupplierId = r.IsDBNull(21) ? (long?)null : r.GetInt64(21),
                                CalendarEntryId = r.IsDBNull(22) ? null : r.GetString(22), ResultReason = r.GetString(23),
                            });
                            suppliers.Add(id, new List<AnkenSupplier>());
                        }
                        if (r.IsDBNull(24)) continue;
                        ((List<AnkenSupplier>)suppliers[id]).Add(new AnkenSupplier
                        {
                            AnkenId = id, SupplierId = r.GetInt64(24), SupplierName = r.GetString(25), ShortName = r.GetString(26),
                            SentAt = r.IsDBNull(27) ? (DateTime?)null : ParseDate(r.GetString(27)),
                            ReceivedAt = r.IsDBNull(28) ? (DateTime?)null : ParseDate(r.GetString(28)),
                            ExtraCost = r.GetString(29), Relaxation = r.GetString(30), Note = r.GetString(31), ResponseStatus = r.GetString(32),
                            PromisedDate = r.IsDBNull(33) ? (DateTime?)null : ParseDate(r.GetString(33)), DeclineReason = r.GetString(34),
                            ValidUntil = r.IsDBNull(35) ? (DateTime?)null : ParseDate(r.GetString(35)),
                        });
                    }
            }
            return projects.Values.Select(p => new ProjectProgress(p, quotes[p.Id].Values, suppliers, today)).ToList();
        }
    }
}
