using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AnkenDesk.Core
{
    // ホームに固定する営業案件（DECISIONS.md 28 のホーム・ダッシュボードの一部）。
    // 本人の表示の好みなので、DBの版は上げずに settings 表へ「固定した順」のID列として保存する。
    public sealed partial class AnkenDb
    {
        public const string PinnedProjectsSettingKey = "home:pinned_projects";

        /// <summary>ホームに固定できる営業案件の上限。ホームの帯に並べるため、多すぎると探す手間が戻る。</summary>
        public const int MaxPinnedProjects = 8;

        /// <summary>固定した順のID。存在しない案件のIDや、壊れた値は読み飛ばす。</summary>
        public IReadOnlyList<Guid> ListPinnedProjectIds()
        {
            var raw = GetSetting(PinnedProjectsSettingKey) ?? "";
            var result = new List<Guid>();
            foreach (var part in raw.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (Guid.TryParseExact(part.Trim(), "N", out var id) && !result.Contains(id)) result.Add(id);
            }
            return result;
        }

        /// <summary>固定した順の営業案件。消えた案件は除く（設定は書き換えない）。</summary>
        public IReadOnlyList<SalesProject> ListPinnedProjects()
        {
            var ids = ListPinnedProjectIds();
            if (ids.Count == 0) return Array.Empty<SalesProject>();
            var projects = ListSalesProjects().ToDictionary(p => p.Id);
            return ids.Where(projects.ContainsKey).Select(id => projects[id]).ToList();
        }

        public bool IsProjectPinned(Guid id) => ListPinnedProjectIds().Contains(id);

        /// <summary>固定は末尾に足し、外すと残りの順を保つ。既に同じ状態なら何もしない。</summary>
        public void SetProjectPinned(Guid id, bool pinned)
        {
            if (GetSalesProject(id) == null) throw new InvalidOperationException("営業案件が見つかりません。");
            var projects = new HashSet<Guid>(ListSalesProjects().Select(p => p.Id));
            var ids = ListPinnedProjectIds().Where(projects.Contains).ToList();
            if (pinned == ids.Contains(id)) return;
            if (pinned)
            {
                if (ids.Count >= MaxPinnedProjects)
                    throw new InvalidOperationException("ホームに固定できる営業案件は" + MaxPinnedProjects.ToString(CultureInfo.InvariantCulture) + "件までです。ほかの案件の固定を外してください。");
                ids.Add(id);
            }
            else ids.Remove(id);
            SetSetting(PinnedProjectsSettingKey, string.Join(",", ids.Select(x => x.ToString("N"))));
        }
    }
}
