using System;
using Microsoft.Data.Sqlite;

namespace AnkenDesk.Core
{
    public sealed partial class AnkenDb
    {
        // この行を外す操作と見積・親への関連の登録を、同じトランザクション内で行う。
        private static void ReplaceProjectPart(SqliteConnection conn, SqliteTransaction tx, ProjectPart source, AnkenInput input)
        {
            if (!string.Equals(source.PartNumber, input.PartNumber.Trim(), StringComparison.Ordinal))
                throw new ArgumentException("登録元の品番と見積の品番を一致させてください。");
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                if (!TryProjectCustomer(cmd, source.ProjectId, out var customerId))
                    throw new InvalidOperationException("登録元の営業案件が見つかりません。");
                cmd.Parameters.Clear();
                if (customerId.HasValue)
                {
                    cmd.CommandText = "SELECT COUNT(*) FROM client WHERE id=$client AND customer_id=$customer";
                    cmd.Parameters.AddWithValue("$client", input.ClientId);
                    cmd.Parameters.AddWithValue("$customer", customerId.Value);
                    if (Count(cmd) != 1) throw new InvalidOperationException("営業案件と同じ得意先の種別を選んでください。");
                    cmd.Parameters.Clear();
                }
                cmd.Parameters.AddWithValue("$p", source.ProjectId.ToString("N"));
                cmd.CommandText = "SELECT a.part_number FROM sales_project_anken l JOIN anken a ON a.id=l.anken_id WHERE l.project_id=$p";
                using (var reader = cmd.ExecuteReader())
                    while (reader.Read())
                        if (string.Equals(reader.GetString(0).Trim(), source.PartNumber, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidOperationException("この品番の見積が同じ営業案件にあります。登録済みの見積を確認してください。");

                cmd.CommandText = "DELETE FROM project_part WHERE id=$id AND project_id=$p AND part_number=$num AND part_name=$name";
                cmd.Parameters.AddWithValue("$id", source.Id.ToString("N"));
                cmd.Parameters.AddWithValue("$num", source.PartNumber);
                cmd.Parameters.AddWithValue("$name", source.PartName);
                if (cmd.ExecuteNonQuery() != 1)
                    throw new InvalidOperationException("登録元の品番が変更されたか、既に外されています。案件を読み直してください。");
            }
        }
    }
}
