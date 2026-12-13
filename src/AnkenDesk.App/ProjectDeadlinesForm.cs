using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>
    /// 期限が過ぎた・近い営業案件の一覧（ホームの知らせから開く）。選んだ案件を案件画面で開く。DBは読むだけ。
    /// </summary>
    internal sealed class ProjectDeadlinesForm : Form
    {
        private readonly DataGridView _grid = new DataGridView();

        public ProjectDeadlinesForm(IReadOnlyList<ProjectDeadline> deadlines)
        {
            UiStyle.Apply(this);
            Text = "期限が近い営業案件";
            ClientSize = new Size(900, 520);
            MinimumSize = new Size(640, 360);
            StartPosition = FormStartPosition.CenterParent;

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 3 };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
            root.Controls.Add(new Label
            {
                Dock = DockStyle.Fill,
                Text = "進行中の営業案件のうち、期限を過ぎたものと、" + ProjectDeadlines.SoonDays + "日以内（本日を含む）に期限が来るもの。\r\n"
                    + "ダブルクリックか「案件画面を開く」で、その案件を開きます。",
            }, 0, 0);

            _grid.Dock = DockStyle.Fill;
            _grid.ReadOnly = true;
            _grid.AllowUserToAddRows = false;
            _grid.AllowUserToDeleteRows = false;
            _grid.AllowUserToResizeRows = false;
            _grid.RowHeadersVisible = false;
            _grid.BackgroundColor = Color.White;
            _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _grid.MultiSelect = false;
            _grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
            _grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            AddColumn("状態", 150);
            AddColumn("期限", 110);
            AddColumn("得意先", 150);
            var name = AddColumn("案件", 300);
            name.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            name.MinimumWidth = 160;
            AddColumn("種別", 110);
            foreach (var d in deadlines)
            {
                var idx = _grid.Rows.Add(
                    d.StateText,
                    d.Project.DueDate!.Value.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture),
                    ProjectTree.CustomerLabel(d.Project),
                    d.Path,
                    d.Project.Kind);
                var row = _grid.Rows[idx];
                row.Tag = d.Project.Id;
                row.Cells[0].Style.Font = new Font(Font, FontStyle.Bold);
                if (d.IsOverdue)
                {
                    row.Cells[0].Style.ForeColor = UiStyle.Danger;
                }
            }

            _grid.CellDoubleClick += (s, e) =>
            {
                if (e.RowIndex >= 0)
                {
                    OpenSelected();
                }
            };
            root.Controls.Add(_grid, 0, 1);

            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 8, 0, 0) };
            var close = UiStyle.CreateButton("閉じる", false, 140);
            close.DialogResult = DialogResult.Cancel;
            var open = UiStyle.CreateButton("案件画面を開く", true, 200);
            open.Click += (s, e) => OpenSelected();
            buttons.Controls.Add(close);
            buttons.Controls.Add(open);
            root.Controls.Add(buttons, 0, 2);
            Controls.Add(root);
            CancelButton = close;
        }

        /// <summary>選んだ案件。「案件画面を開く」で閉じたときだけ値がある。</summary>
        public Guid? SelectedProjectId { get; private set; }

        private DataGridViewColumn AddColumn(string header, int width)
        {
            var col = new DataGridViewTextBoxColumn { HeaderText = header, Width = width, SortMode = DataGridViewColumnSortMode.NotSortable };
            _grid.Columns.Add(col);
            return col;
        }

        private void OpenSelected()
        {
            if (!(_grid.CurrentRow?.Tag is Guid id))
            {
                MessageBox.Show(this, "一覧から案件を選んでください。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            SelectedProjectId = id;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
