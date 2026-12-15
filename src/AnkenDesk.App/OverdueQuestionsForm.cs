using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>
    /// 回答期限を過ぎた未回答の確認事項（ホームの知らせから開く。PROJECT_QUESTIONS.md）。
    /// 選んだ確認事項の案件を、案件画面の「確認事項」タブで開く。DBは読むだけ。
    /// </summary>
    internal sealed class OverdueQuestionsForm : Form
    {
        private readonly DataGridView _grid = new DataGridView();

        public OverdueQuestionsForm(IReadOnlyList<ProjectQuestion> questions, DateTime today)
        {
            UiStyle.Apply(this);
            Text = "回答期限を過ぎた確認事項";
            ClientSize = new Size(1000, 520);
            MinimumSize = new Size(640, 360);
            StartPosition = FormStartPosition.CenterParent;

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 3 };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
            root.Controls.Add(new Label
            {
                Dock = DockStyle.Fill,
                Text = "進行中の営業案件の確認事項のうち、未回答のまま回答期限を過ぎたもの（期限の古い順）。\r\n"
                    + "ダブルクリックか「案件画面を開く」で、その案件の「確認事項」を開きます。",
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
            AddColumn("状態", 170);
            AddColumn("回答期限", 100);
            AddColumn("得意先", 130);
            AddColumn("案件", 200);
            var question = AddColumn("確かめること", 260);
            question.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            question.MinimumWidth = 160;
            question.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            AddColumn("誰に", 110);
            var bold = new Font(Font, FontStyle.Bold);
            Disposed += (s, e) => bold.Dispose();
            foreach (var q in questions)
            {
                var idx = _grid.Rows.Add(
                    q.StateText(today),
                    q.DueDate?.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture) ?? "",
                    q.CustomerName.Length == 0 ? "（" + ProjectTree.NoCustomer + "）" : q.CustomerName,
                    q.ProjectName,
                    q.Question.Replace("\n", " "),
                    q.AskTo);
                var row = _grid.Rows[idx];
                row.Tag = q.ProjectId;
                row.Cells[0].Style.Font = bold;
                row.Cells[0].Style.ForeColor = UiStyle.Danger;
            }

            _grid.CellDoubleClick += (s, e) =>
            {
                if (e.RowIndex >= 0) OpenSelected();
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

        /// <summary>選んだ確認事項の案件。「案件画面を開く」で閉じたときだけ値がある。</summary>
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
                MessageBox.Show(this, "一覧から確認事項を選んでください。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            SelectedProjectId = id;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
