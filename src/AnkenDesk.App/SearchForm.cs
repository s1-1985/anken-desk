using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>
    /// 全案件を横断して探す（案件の情報・メモ・メールの件名・回答のメモ・ファイル名）。読むだけ。
    /// 「案件の記憶・判断」タブは、営業案件の記憶を案件をまたいで探す（DECISIONS 07。MEMORY_SEARCH.md）。
    /// </summary>
    internal sealed class SearchForm : Form
    {
        private readonly AppServices _services;
        private readonly TextBox _query = new TextBox();
        private readonly ListView _list = new ListView();
        private readonly Label _summary = new Label();
        private readonly ListView _memoryList = new ListView();
        private readonly CheckBox _includeInactive = new CheckBox { Text = "撤回・失効・期限切れの記憶も含める", AutoSize = true, Dock = DockStyle.Left };
        private readonly TabControl _tabs = new TabControl { Dock = DockStyle.Fill };
        private readonly TabPage _quoteTab = new TabPage("見積・品番") { Padding = new Padding(6) };
        private readonly TabPage _memoryTab = new TabPage("案件の記憶・判断") { Padding = new Padding(6) };
        private IReadOnlyList<SearchHit> _hits = new List<SearchHit>();
        private MemorySearchResult _memory = new MemorySearchResult();

        public SearchForm(AppServices services)
        {
            _services = services;
            UiStyle.Apply(this);
            Text = "横断検索";
            ClientSize = new Size(1200, 740);

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(16, 10, 16, 12),
                ColumnCount = 1,
                RowCount = 5,
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 68));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));

            layout.Controls.Add(new Label { Text = "横断検索", Font = new Font("BIZ UDPGothic", 18F, FontStyle.Bold), Dock = DockStyle.Fill }, 0, 0);
            layout.Controls.Add(new Label
            {
                Text = "全案件の、案件の情報・メモ・メールの件名・回答のメモ・ファイル名と、営業案件の記憶・判断から探します。空白で区切った語が、すべて含まれるものが出ます。ダブルクリックで、案件（ファイルならそのファイル、記憶ならその案件の記憶）を開きます。",
                Dock = DockStyle.Fill,
                ForeColor = Color.FromArgb(90, 96, 100),
            }, 0, 1);

            var searchBar = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = new Padding(3, 0, 3, 0), ColumnCount = 3, RowCount = 1 };
            searchBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
            searchBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            searchBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 148));
            searchBar.Controls.Add(new Label { Text = "探す語", TextAlign = ContentAlignment.MiddleLeft, Dock = DockStyle.Fill }, 0, 0);
            _query.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            searchBar.Controls.Add(_query, 1, 0);
            var go = UiStyle.CreateButton("検索", true, 140);
            go.Dock = DockStyle.Fill;
            go.Click += (s, e) => Search();
            searchBar.Controls.Add(go, 2, 0);
            layout.Controls.Add(searchBar, 0, 2);
            AcceptButton = go;

            _list.Dock = DockStyle.Fill;
            _list.View = View.Details;
            _list.FullRowSelect = true;
            _list.GridLines = true;
            _list.HideSelection = false;
            _list.MultiSelect = false;
            _list.Columns.Add("案件", 320);
            _list.Columns.Add("種類", 80);
            _list.Columns.Add("内容", 740);
            _list.DoubleClick += (s, e) => OpenSelected();
            _quoteTab.Controls.Add(_list);

            _memoryList.Dock = DockStyle.Fill;
            _memoryList.View = View.Details;
            _memoryList.FullRowSelect = true;
            _memoryList.GridLines = true;
            _memoryList.HideSelection = false;
            _memoryList.MultiSelect = false;
            _memoryList.Columns.Add("営業案件", 260);
            _memoryList.Columns.Add("状態", 150);
            _memoryList.Columns.Add("種類", 100);
            _memoryList.Columns.Add("発生日", 100);
            _memoryList.Columns.Add("件名", 220);
            _memoryList.Columns.Add("本文", 400);
            _memoryList.DoubleClick += (s, e) => OpenSelected();
            var memoryTop = new Panel { Dock = DockStyle.Top, Height = 36 };
            memoryTop.Controls.Add(_includeInactive);
            _includeInactive.CheckedChanged += (s, e) => { if (_query.Text.Trim().Length > 0) Search(); };
            _memoryTab.Controls.Add(_memoryList);
            _memoryTab.Controls.Add(memoryTop);
            _tabs.TabPages.Add(_quoteTab);
            _tabs.TabPages.Add(_memoryTab);
            layout.Controls.Add(_tabs, 0, 3);

            var actions = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = new Padding(3, 0, 3, 0), ColumnCount = 3, RowCount = 1 };
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 148));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 148));
            _summary.Dock = DockStyle.Fill;
            _summary.TextAlign = ContentAlignment.MiddleLeft;
            actions.Controls.Add(_summary, 0, 0);
            var open = UiStyle.CreateButton("開く", true, 140);
            open.Dock = DockStyle.Fill;
            open.Click += (s, e) => OpenSelected();
            actions.Controls.Add(open, 1, 0);
            var close = UiStyle.CreateButton("閉じる", false, 140);
            close.Dock = DockStyle.Fill;
            close.Click += (s, e) => Close();
            actions.Controls.Add(close, 2, 0);
            layout.Controls.Add(actions, 0, 4);
            Controls.Add(layout);
            CancelButton = close;
            ActiveControl = _query;
        }

        private void Search()
        {
            var q = _query.Text;
            if (q.Trim().Length == 0)
            {
                return;
            }

            var db = _services.Db;
            var root = _services.WorkspaceRoot;
            var includeInactive = _includeInactive.Checked;
            string memoryError = "";
            try
            {
                _hits = Background.Run<IReadOnlyList<SearchHit>>(this, "探しています。\r\nしばらくお待ちください。", () => GlobalSearch.Run(db, root, q));
            }
            catch (InvalidOperationException ex)
            {
                MessageBox.Show(this, "検索できませんでした。\r\n\r\n" + ex.Message, "横断検索", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            try
            {
                _memory = Background.Run(this, "案件の記憶を探しています。", () =>
                {
                    var store = LocalDocumentStore.OpenExisting(Path.Combine(root, "_案件デスク資料"));
                    return store == null ? new MemorySearchResult() : store.SearchProjectMemory(q, includeInactive, DateTime.Today);
                });
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException
                || ex is InvalidOperationException || ex is ArgumentException || ex is System.Runtime.Serialization.SerializationException)
            {
                _memory = new MemorySearchResult();
                memoryError = "▲ 案件の記憶を探せなかった：" + ex.Message;
            }

            ShowMemory(memoryError);

            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (var h in _hits)
            {
                var item = new ListViewItem(Home.Title(h.Anken) + "　" + h.Anken.ClientName);
                item.SubItems.Add(h.Kind);
                item.SubItems.Add(h.Text);
                _list.Items.Add(item);
            }

            _list.EndUpdate();
            _quoteTab.Text = "見積・品番（" + _hits.Count + "件）";
            _summary.Text = (_hits.Count == 0 ? "見積・品番：見つかりません" : "見積・品番：" + _hits.Count + " 件" + (_hits.Count >= 500 ? "（多いので、先頭の500件）" : ""))
                + "　／　案件の記憶・判断：" + _memory.Hits.Count + " 件" + (_memory.Truncated ? "（多いので、先頭の" + LocalDocumentStore.MemorySearchMax + "件）" : "")
                + (memoryError.Length > 0 ? "　" + memoryError : "")
                + (_memory.Problems.Count > 0 ? "　▲ 読めなかった案件の記憶 " + _memory.Problems.Count + "件（記憶のタブの下に理由）" : "");
            if (_hits.Count == 0 && _memory.Hits.Count > 0) _tabs.SelectedTab = _memoryTab;
        }

        private void ShowMemory(string error)
        {
            var projects = _services.Db.ListSalesProjects().ToDictionary(p => p.Id);
            _memoryList.BeginUpdate();
            _memoryList.Items.Clear();
            foreach (var h in _memory.Hits)
            {
                var name = projects.TryGetValue(h.ProjectId, out var p)
                    ? p.Name + "　" + ProjectTree.CustomerLabel(p)
                    : "（案件が見つからない）" + h.ProjectId.ToString("N");
                var item = new ListViewItem(name);
                item.SubItems.Add(h.StateLabel);
                item.SubItems.Add(h.Entry.Kind);
                item.SubItems.Add(FormatDay(h.Entry.OccurredOn));
                item.SubItems.Add(h.Entry.Title);
                item.SubItems.Add(OneLine(h.Entry.Content));
                if (h.Inactive) item.ForeColor = Color.FromArgb(110, 110, 110);
                _memoryList.Items.Add(item);
            }

            foreach (var problem in _memory.Problems)
            {
                var item = new ListViewItem("▲ 読めなかった案件の記憶");
                item.SubItems.Add("");
                item.SubItems.Add("");
                item.SubItems.Add("");
                item.SubItems.Add("");
                item.SubItems.Add(problem);
                _memoryList.Items.Add(item);
            }

            if (error.Length > 0)
            {
                var item = new ListViewItem(error);
                _memoryList.Items.Add(item);
            }

            _memoryList.EndUpdate();
            _memoryTab.Text = "案件の記憶・判断（" + _memory.Hits.Count + "件）";
        }

        private static string FormatDay(string yyyymmdd) =>
            DateTime.TryParseExact(yyyymmdd, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture) : yyyymmdd;

        private static string OneLine(string text)
        {
            var line = text.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ');
            return line.Length > 120 ? line.Substring(0, 120) + "…" : line;
        }

        private void OpenSelected()
        {
            if (_tabs.SelectedTab == _memoryTab)
            {
                if (_memoryList.SelectedIndices.Count == 0 || _memoryList.SelectedIndices[0] >= _memory.Hits.Count) return;
                var hit = _memory.Hits[_memoryList.SelectedIndices[0]];
                if (_services.NavigateToMemory != null) _services.NavigateToMemory(hit.ProjectId);
                return;
            }

            if (_list.SelectedIndices.Count == 0)
            {
                return;
            }

            var h = _hits[_list.SelectedIndices[0]];
            if (h.Kind == "ファイル" && h.Path != null)
            {
                try
                {
                    Process.Start(new ProcessStartInfo(h.Path) { UseShellExecute = true });
                }
                catch (System.ComponentModel.Win32Exception ex)
                {
                    MessageBox.Show(this, "開けませんでした。\r\n\r\n" + ex.Message, "横断検索", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }

                return;
            }

            if (_services.NavigateToAnken != null)
            {
                _services.NavigateToAnken(h.Anken.Id);
                return;
            }

            using (var dlg = new AnkenDetailForm(_services, h.Anken.Id))
            {
                dlg.ShowDialog(this);
            }
        }
    }
}
