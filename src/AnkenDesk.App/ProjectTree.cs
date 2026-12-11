using System;
using System.Collections.Generic;
using System.Linq;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>
    /// 営業案件を、得意先（会社）→案件→中の案件の順に並べる（PROJECT_HIERARCHY.md）。
    /// 得意先の名前順、同じ得意先の中は進行中を先に、名前順。中の案件は親のすぐ下に字下げして並べる。
    /// </summary>
    internal static class ProjectTree
    {
        public const string NoCustomer = "得意先未設定";

        public static string CustomerLabel(SalesProject project)
            => project.CustomerId.HasValue && project.CustomerName.Length > 0 ? project.CustomerName : NoCustomer;

        public static List<Node> Order(IEnumerable<SalesProject> projects)
        {
            var list = projects.ToList();
            var ids = new HashSet<Guid>(list.Select(p => p.Id));
            // 親が一覧に無い（絞り込みで外れた）案件は、一番上として扱う
            var byParent = list.ToLookup(p => p.ParentId.HasValue && ids.Contains(p.ParentId.Value) ? p.ParentId : null);
            var result = new List<Node>();

            void Add(IEnumerable<SalesProject> level, int depth)
            {
                foreach (var p in level.OrderBy(x => x.IsClosed).ThenBy(x => x.Name, StringComparer.CurrentCulture))
                {
                    result.Add(new Node(p, depth));
                    Add(byParent[p.Id], depth + 1);
                }
            }

            // 得意先ごとにまとめる（未設定は最後）
            foreach (var group in byParent[null].GroupBy(p => p.CustomerId)
                .OrderBy(g => g.Key.HasValue ? 0 : 1).ThenBy(g => CustomerLabel(g.First()), StringComparer.CurrentCulture))
            {
                Add(group, 0);
            }

            return result;
        }

        internal sealed class Node
        {
            public Node(SalesProject project, int depth)
            {
                Project = project;
                Depth = depth;
            }

            public SalesProject Project { get; }

            public int Depth { get; }

            /// <summary>中の案件の字下げ（「└ 」）。一番上の案件は空。</summary>
            public string Indent => Depth == 0 ? "" : new string('　', Depth - 1) + "└ ";
        }
    }
}
