using System;
using System.Collections.Generic;
using System.Drawing;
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

        public ProjectClosureDialog(AppServices services, SalesProject project, int openChildren)
        {
            _services = services;
            _project = project;
            _close = !project.IsClosed;
            UiStyle.Apply(this);
            Text = _close ? "案件を完了にする" : "案件を再開する";
            ClientSize = new Size(720, _close ? 640 : 380);
            MinimumSize = new Size(560, _close ? 560 : 340);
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
            Controls.Add(root);
            CancelButton = cancel;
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
