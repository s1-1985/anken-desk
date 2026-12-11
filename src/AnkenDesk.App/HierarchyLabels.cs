using System;
using System.Collections.Generic;
using System.Linq;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>
    /// 一覧の各行（品番別の見積）に、得意先（会社）と営業案件の名前を添えるための対応表（PROJECT_HIERARCHY.md 第4段階）。
    /// 画面を読み直すたびに作り直す。DBは読むだけ。
    /// </summary>
    internal sealed class HierarchyLabels
    {
        private readonly Dictionary<long, string> _companyByClient;
        private readonly Dictionary<long, string> _projectByQuote;

        private HierarchyLabels(Dictionary<long, string> companyByClient, Dictionary<long, string> projectByQuote)
        {
            _companyByClient = companyByClient;
            _projectByQuote = projectByQuote;
        }

        public static HierarchyLabels Load(AnkenDb db)
        {
            var customers = db.ListCustomers().ToDictionary(c => c.Id, c => c.Name);
            var companyByClient = db.ListClients()
                .Where(c => c.CustomerId.HasValue && customers.ContainsKey(c.CustomerId.Value))
                .ToDictionary(c => c.Id, c => customers[c.CustomerId!.Value]);
            var projects = db.ListSalesProjects().ToDictionary(p => p.Id);
            var projectByQuote = db.ListQuoteProjectLinks().ToDictionary(l => l.Key, l => ProjectPaths.PathOf(l.Value, projects));
            return new HierarchyLabels(companyByClient, projectByQuote);
        }

        /// <summary>得意先・種別が属する得意先（会社）の名前。未設定なら空。</summary>
        public string Company(long clientId) => _companyByClient.TryGetValue(clientId, out var name) ? name : "";

        /// <summary>見積が関連付けられた営業案件（親子をたどった名前）。関連が無ければ空。</summary>
        public string Project(long ankenId) => _projectByQuote.TryGetValue(ankenId, out var path) ? path : "";

        /// <summary>得意先（会社）の名前の一覧（絞り込みの候補）。</summary>
        public IReadOnlyList<string> Companies => _companyByClient.Values.Distinct().OrderBy(n => n, StringComparer.CurrentCulture).ToList();
    }
}
