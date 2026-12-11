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
    /// 案件一覧。ホームと同じ本体の中に、タブのように切り替えて表示する（別の窓は開かない）。
    /// 全案件（終わった案件も）を、状態で絞り込み、検索できる。ダブルクリックで案件画面を開く。
    /// </summary>
    internal sealed class AnkenListView : UserControl
    {
        private readonly AppServices _services;
        private readonly DataGridView _grid = new DataGridView();
        private readonly TextBox _search = new TextBox();
        private readonly ComboBox _status = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly ComboBox _company = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly Label _count = new Label();
        private IReadOnlyList<HomeRow> _rows = new List<HomeRow>();
        private HierarchyLabels? _labels;
        private bool _binding;

        private const string AllCompanies = "すべて";
        private const string NoCompany = "得意先未設定";

        private readonly Action<long> _openAnken;

        public AnkenListView(AppServices services, Action<long> openAnken)
        {
            _services = services;
            _openAnken = openAnken;
            Dock = DockStyle.Fill;
            BackColor = UiStyle.Background;
            Font = new Font("BIZ UDPGothic", 11F);
            Padding = new Padding(24, 16, 24, 16);

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (var height in new[] { 44, 42, 60, 52 })
            {
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            }
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var title = new Label { Text = "案件一覧", Font = new Font("BIZ UDPGothic", 22F, FontStyle.Bold), Dock = DockStyle.Fill };
            var sub = new Label
            {
                Text = "登録した全案件（終わった案件も）。ダブルクリックで案件画面を開きます。",
                Dock = DockStyle.Fill,
                ForeColor = Color.FromArgb(90, 96, 100),
            };
            layout.Controls.Add(title, 0, 0);
            layout.Controls.Add(sub, 0, 1);

            var filters = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 2, Margin = new Padding(3, 0, 3, 0) };
            filters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            filters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            filters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            filters.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            filters.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            filters.Controls.Add(new Label { Text = "検索（品番・日付・調達先・得意先・営業案件）", Dock = DockStyle.Fill, AutoEllipsis = true }, 0, 0);
            filters.Controls.Add(new Label { Text = "得意先（会社）", Dock = DockStyle.Fill }, 1, 0);
            filters.Controls.Add(new Label { Text = "状態", Dock = DockStyle.Fill }, 2, 0);
            _search.Dock = DockStyle.Top;
            _search.TextChanged += (s, e) => Apply();
            filters.Controls.Add(_search, 0, 1);
            _company.Dock = DockStyle.Top;
            _company.SelectedIndexChanged += (s, e) =>
            {
                if (!_binding)
                {
                    Apply();
                }
            };
            filters.Controls.Add(_company, 1, 1);
            _status.Dock = DockStyle.Top;
            _status.Items.Add("すべて");
            _status.Items.AddRange(AnkenStatus.All);
            _status.SelectedIndex = 0;
            _status.SelectedIndexChanged += (s, e) => Apply();
            filters.Controls.Add(_status, 2, 1);
            layout.Controls.Add(filters, 0, 2);

            var actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = new Padding(3, 0, 3, 0) };
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 238));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 168));
            _count.Dock = DockStyle.Fill;
            _count.TextAlign = ContentAlignment.MiddleLeft;
            var explorer = UiStyle.CreateButton("エクスプローラーで開く", false, 230);
            explorer.Dock = DockStyle.Fill;
            explorer.Click += (s, e) => OpenFolder();
            var open = UiStyle.CreateButton("案件を開く", true, 160);
            open.Dock = DockStyle.Fill;
            open.Click += (s, e) => OpenDetail();
            actions.Controls.Add(_count, 0, 0);
            actions.Controls.Add(explorer, 1, 0);
            actions.Controls.Add(open, 2, 0);
            layout.Controls.Add(actions, 0, 3);

            _grid.Dock = DockStyle.Fill;
            _grid.ReadOnly = true;
            _grid.AllowUserToAddRows = false;
            _grid.AllowUserToDeleteRows = false;
            _grid.AllowUserToResizeRows = false;
            _grid.RowHeadersVisible = false;
            _grid.BackgroundColor = Color.White;
            _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _grid.MultiSelect = false;
            _grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            _grid.BorderStyle = BorderStyle.FixedSingle;
            _grid.EnableHeadersVisualStyles = false;
            _grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(228, 231, 226);
            _grid.ColumnHeadersDefaultCellStyle.ForeColor = UiStyle.Text;
            _grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(247, 248, 246);
            _grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            AddColumn("依頼日", 110);
            AddColumn("得意先（会社）", 150);
            AddColumn("得意先・種別", 190);
            AddColumn("営業案件", 200);
            AddColumn("品番", 170);
            AddColumn("品名", 170);
            AddColumn("備考", 130);
            AddColumn("状態", 150);
            AddColumn("回答期限", 110);
            var progress = AddColumn("回答状況", 240);
            progress.MinimumWidth = 190;
            progress.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            _grid.CellDoubleClick += (s, e) =>
            {
                if (e.RowIndex >= 0)
                {
                    OpenDetail();
                }
            };

            layout.Controls.Add(_grid, 0, 4);
            Controls.Add(layout);
            Reload();
        }

        private DataGridViewColumn AddColumn(string header, int width)
        {
            var col = new DataGridViewTextBoxColumn { HeaderText = header, Width = width, SortMode = DataGridViewColumnSortMode.NotSortable };
            _grid.Columns.Add(col);
            return col;
        }

        /// <summary>DBから読み直して表示する（本体に戻ったとき、案件画面から戻ったときに呼ぶ）。</summary>
        public void Reload()
        {
            var today = DateTime.Today;
            _rows = Home.Build(_services.Db.ListAnkens(), _services.Db.ListAllAnkenSuppliers(), today)
                .OrderByDescending(r => r.Anken.RequestDate).ThenByDescending(r => r.Anken.Id).ToList();
            _labels = HierarchyLabels.Load(_services.Db);
            BindCompanies();
            Apply();
        }

        /// <summary>得意先（会社）の絞り込み候補を作り直す。選んでいた会社が残っていれば、そのまま選ぶ。</summary>
        private void BindCompanies()
        {
            var keep = _company.SelectedItem as string;
            _binding = true;
            try
            {
                _company.Items.Clear();
                _company.Items.Add(AllCompanies);
                foreach (var name in _labels!.Companies)
                {
                    _company.Items.Add(name);
                }

                _company.Items.Add(NoCompany);
                var index = keep == null ? 0 : _company.Items.IndexOf(keep);
                _company.SelectedIndex = index < 0 ? 0 : index;
            }
            finally
            {
                _binding = false;
            }
        }

        private void Apply()
        {
            var keep = _grid.CurrentRow == null ? -1 : (_grid.CurrentRow.Tag is HomeRow r0 ? r0.Anken.Id : -1);
            var status = _status.SelectedIndex <= 0 ? null : (string)_status.SelectedItem!;
            var labels = _labels ?? HierarchyLabels.Load(_services.Db);
            // 先頭は「すべて」、末尾は「得意先未設定」。会社名がこの2つと同じでも取り違えないよう、位置で判断する。
            var unsetOnly = _company.Items.Count > 1 && _company.SelectedIndex == _company.Items.Count - 1;
            var company = _company.SelectedIndex <= 0 || unsetOnly ? null : (string)_company.SelectedItem!;
            var rows = Home.Filter(_rows, HomeFilter.All, _search.Text, r => new[] { labels.Company(r.Anken.ClientId), labels.Project(r.Anken.Id) })
                .Where(r => status == null || r.Anken.Status == status)
                .Where(r => unsetOnly ? labels.Company(r.Anken.ClientId).Length == 0 : company == null || labels.Company(r.Anken.ClientId) == company)
                .ToList();

            _grid.Rows.Clear();
            foreach (var r in rows)
            {
                var a = r.Anken;
                var idx = _grid.Rows.Add(
                    a.RequestDate.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture),
                    labels.Company(a.ClientId),
                    a.ClientName,
                    labels.Project(a.Id),
                    a.PartNumber,
                    a.PartName,
                    a.Note,
                    Home.StatusMark(r) + r.StatusText,
                    a.ReplyDueDate.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture),
                    r.ProgressText());
                _grid.Rows[idx].Tag = r;
                if (a.Id == keep)
                {
                    _grid.CurrentCell = _grid.Rows[idx].Cells[0];
                }
            }

            _count.Text = rows.Count + " 件（全 " + _rows.Count + " 件）";
        }

        private HomeRow? Selected()
        {
            return _grid.CurrentRow == null ? null : _grid.CurrentRow.Tag as HomeRow;
        }

        private void OpenDetail()
        {
            var r = Selected();
            if (r == null)
            {
                MessageBox.Show(this, "一覧から案件を選んでください。", "案件一覧", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            _openAnken(r.Anken.Id);
        }

        private void OpenFolder()
        {
            var r = Selected();
            if (r == null)
            {
                MessageBox.Show(this, "一覧から案件を選んでください。", "案件一覧", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var full = Path.Combine(_services.WorkspaceRoot, r.Anken.FolderPath);
            if (!Directory.Exists(full))
            {
                MessageBox.Show(this, "フォルダが見つかりません。\r\n" + full + "\r\n\r\n（Work spaceの場所を変えた、またはフォルダを移動・削除した可能性があります）",
                    "案件一覧", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + full + "\"") { UseShellExecute = true });
        }
    }
}
