using System;
using System.Collections.Generic;

namespace AnkenDesk.Core
{
    /// <summary>営業案件の親子をたどった表示名（例：「親の案件 ＞ 中の案件」）。一覧で、品番がどの案件のものかを示すのに使う。</summary>
    public static class ProjectPaths
    {
        public const string Separator = " ＞ ";

        /// <summary>
        /// 一番上の案件から、指定の案件までの名前を区切りでつなぐ。見つからなければ空。
        /// 親がたどれない（一覧に無い）ときは、たどれたところまで。親子が循環していても止まる。
        /// </summary>
        public static string PathOf(Guid projectId, IReadOnlyDictionary<Guid, SalesProject> projects)
        {
            var names = new List<string>();
            var seen = new HashSet<Guid>();
            Guid? current = projectId;
            while (current.HasValue && seen.Add(current.Value) && projects.TryGetValue(current.Value, out var project))
            {
                names.Insert(0, project.Name);
                current = project.ParentId;
            }

            return string.Join(Separator, names);
        }
    }
}
