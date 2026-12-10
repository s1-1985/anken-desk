using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>全案件を横断して探す（案件の情報・メモ・メールの件名・回答のメモ・ファイル名）。読むだけ。</summary>
    internal sealed class SearchForm : Form
    {
        private readonly AppServices _services;
        private readonly TextBox _query = new TextBox();
        private readonly ListView _list = new ListView();
        private readonly Label _summary = new Label();
        private IReadOnlyList<SearchHit> _hits = new List<SearchHit>();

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
                Text = "全案件の、案件の情報・メモ・メールの件名・回答のメモ・ファイル名から探します。空白で区切った語が、すべて含まれるものが出ます。ダブルクリックで、案件（ファイルならそのファイル）を開きます。",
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
            layout.Controls.Add(_list, 0, 3);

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
            try
            {
                _hits = Background.Run<IReadOnlyList<SearchHit>>(this, "探しています。\r\nしばらくお待ちください。", () => GlobalSearch.Run(db, root, q));
            }
            catch (InvalidOperationException ex)
            {
                MessageBox.Show(this, "検索できませんでした。\r\n\r\n" + ex.Message, "横断検索", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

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
            _summary.Text = _hits.Count == 0 ? "見つかりません" : _hits.Count + " 件" + (_hits.Count >= 500 ? "（多いので、先頭の500件）" : "");
        }

        private void OpenSelected()
        {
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
