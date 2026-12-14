using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>
    /// 営業案件を完了にする（結果・理由・教訓を記録する）、または再開する（理由を記録する）。
    /// 記録は消さずに残る。中の案件は変えない。
    /// </summary>
    internal sealed class ProjectClosureDialog : Form
    {
        private readonly AppServices _services;
        private readonly SalesProject _project;
        private readonly bool _close;
        private readonly List<RadioButton> _outcomes = new List<RadioButton>();
        private readonly TextBox _reason = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, MaxLength = 8000 };
        private readonly TextBox _lesson = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, MaxLength = 8000 };
        // 完了のときの参考：同じ得意先・種類の過去の理由・教訓（DECISIONS.md 14 の再利用）。読むだけ。
        private readonly DataGridView _pastGrid = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false,
            AllowUserToDeleteRows = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, RowHeadersVisible = false };
        private readonly TextBox _pastText = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
        private IReadOnlyList<ProjectLesson> _past = new List<ProjectLesson>();

        public ProjectClosureDialog(AppServices services, SalesProject project, int openChildren)
        {
            _services = services;
            _project = project;
            _close = !project.IsClosed;
            UiStyle.Apply(this);
            Text = _close ? "案件を完了にする" : "案件を再開する";
            if (_close)
            {
                _past = ProjectLessons.Related(project.Id, project.CustomerId, project.Kind,
                    services.Db.ListSalesProjects(), services.Db.ListAllProjectEvents(), 30);
            }

            var withPast = _past.Count > 0;
            ClientSize = new Size(withPast ? 1200 : 720, _close ? 640 : 380);
            MinimumSize = new Size(withPast ? 900 : 560, _close ? 560 : 340);
            StartPosition = FormStartPosition.CenterParent;

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1 };
            var head = "案件：" + project.Name + "（" + ProjectTree.CustomerLabel(project) + "）";
            if (_close)
            {
                AddRow(root, new Label { Dock = DockStyle.Fill, Text = head + "\r\n結果を選び、理由と教訓（次に生かすこと）を書いてください。理由と教訓は空でも完了できます。" }, 52);
                if (openChildren > 0)
                {
                    AddRow(root, new Label
                    {
                        Dock = DockStyle.Fill,
                        Text = "▲ この案件の中に、進行中の案件が " + openChildren + "件あります。中の案件は進行中のまま残ります。",
                        ForeColor = UiStyle.Danger,
                    }, 26);
                }
                AddRow(root, new Label { Dock = DockStyle.Fill, Text = "結果", Font = new Font(Font, FontStyle.Bold) }, 26);
                var group = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
                foreach (var outcome in ProjectOutcomes.All)
                {
                    var radio = new RadioButton { Text = ProjectOutcomes.Describe(outcome), Tag = outcome, AutoSize = true, Margin = new Padding(3, 2, 3, 2) };
                    _outcomes.Add(radio);
                    group.Controls.Add(radio);
                }

                AddRow(root, group, 116);
                AddRow(root, new Label { Dock = DockStyle.Fill, Text = "理由", Font = new Font(Font, FontStyle.Bold) }, 26);
                AddRow(root, _reason, 50, SizeType.Percent);
                AddRow(root, new Label { Dock = DockStyle.Fill, Text = "教訓（次に生かすこと）", Font = new Font(Font, FontStyle.Bold) }, 26);
                AddRow(root, _lesson, 50, SizeType.Percent);
            }
            else
            {
                AddRow(root, new Label { Dock = DockStyle.Fill, Text = head + "\r\n再開する理由を書いてください（空でも再開できます）。前の完了の記録は残ります。" }, 52);
                AddRow(root, new Label { Dock = DockStyle.Fill, Text = "再開の理由", Font = new Font(Font, FontStyle.Bold) }, 26);
                AddRow(root, _reason, 100, SizeType.Percent);
            }

            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 8, 0, 0) };
            var cancel = UiStyle.CreateButton("やめる", false, 140);
            cancel.DialogResult = DialogResult.Cancel;
            var ok = UiStyle.CreateButton(_close ? "完了にする" : "再開する", true, 180);
            ok.Click += (s, e) => Commit();
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(ok);
            AddRow(root, buttons, 60);
            if (withPast)
            {
                // 左に記録の欄、右に参考の過去の教訓。記録の欄は、参考が無いときと同じ幅（720）に固定する。
                var split = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
                split.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 720));
                split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                split.Controls.Add(root, 0, 0);
                split.Controls.Add(BuildPast(), 1, 0);
                Controls.Add(split);
            }
            else
            {
                Controls.Add(root);
            }

            CancelButton = cancel;
        }

        private Control BuildPast()
        {
            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(0, 16, 16, 16), ColumnCount = 1, RowCount = 3 };
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
            panel.Controls.Add(new Label
            {
                Dock = DockStyle.Fill,
                Text = "参考：同じ得意先・種類の過去の教訓（" + _past.Count + "件）\r\n行を選ぶと、下に全文（読むだけ）",
            }, 0, 0);
            _pastGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "一致", Width = 120 });
            _pastGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "案件", Width = 140 });
            _pastGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "結果", Width = 80 });
            _pastGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "教訓", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, MinimumWidth = 100 });
            foreach (var l in _past)
            {
                var row = _pastGrid.Rows.Add(l.Match, l.Path, l.Outcome, l.Lesson.Length > 0 ? l.Lesson : "（教訓なし。理由のみ）");
                _pastGrid.Rows[row].Tag = l; // 見出しで並べ替えても、行から元の教訓を引けるようにする
            }

            _pastGrid.SelectionChanged += (s, e) => ShowPast();
            panel.Controls.Add(_pastGrid, 0, 1);
            panel.Controls.Add(_pastText, 0, 2);
            ShowPast();
            return panel;
        }

        private void ShowPast()
        {
            // 行の番号ではなく、行に持たせた教訓を読む（見出しで並べ替えると、番号と一覧の順がずれるため）
            if (!(_pastGrid.CurrentRow?.Tag is ProjectLesson l))
            {
                _pastText.Text = "";
                return;
            }

            _pastText.Text = l.Path + "（" + l.CustomerLabel + "・" + l.Kind + "）　" + l.Match + "\r\n完了日：" + l.At.LocalDateTime.ToString("yyyy/MM/dd")
                + "　結果：" + l.Outcome + "\r\n\r\n理由：\r\n" + l.Reason + "\r\n\r\n教訓：\r\n" + l.Lesson;
        }

        private static void AddRow(TableLayoutPanel root, Control control, float height, SizeType type = SizeType.Absolute)
        {
            root.RowStyles.Add(new RowStyle(type, height));
            root.Controls.Add(control, 0, root.RowCount);
            root.RowCount++;
        }

        private void Commit()
        {
            try
            {
                if (_close)
                {
                    var outcome = _outcomes.Find(r => r.Checked)?.Tag as string;
                    if (outcome == null)
                    {
                        MessageBox.Show(this, "結果を選んでください。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }

                    _services.Db.CloseSalesProject(_project.Id, _project.Revision, outcome, _reason.Text, _lesson.Text, DateTimeOffset.Now);
                }
                else
                {
                    _services.Db.ReopenSalesProject(_project.Id, _project.Revision, _reason.Text, DateTimeOffset.Now);
                }

                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is Microsoft.Data.Sqlite.SqliteException)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}
