using System.IO;
using System.Linq;

namespace AnkenDesk.Core
{
    public sealed partial class LocalDocumentStore
    {
        /// <summary>
        /// 既に作られた保管庫だけを開く。保管庫の印（保管庫.json）が無ければnullを返し、フォルダも作らない。
        /// ホームで件数を出すだけのために、保管庫を新しく作らないためのもの。
        /// </summary>
        public static LocalDocumentStore? OpenExisting(string root)
        {
            var full = Path.GetFullPath(root);
            if (!File.Exists(Path.Combine(full, "保管庫.json"))) return null;
            return new LocalDocumentStore(full);
        }

        /// <summary>どの営業案件にも関連付いていない受領資料（「資料・未分類」画面の「未分類」）の件数。</summary>
        public int CountUnassigned()
        {
            using (_files.Lock())
            {
                var assigned = new System.Collections.Generic.HashSet<string>(
                    CurrentAssignments(ReadAssignments()).Where(a => a.Active).Select(a => a.ReceiptId));
                return ReadReceipts().Count(r => !assigned.Contains(r.Id));
            }
        }
    }
}
