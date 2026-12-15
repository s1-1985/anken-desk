using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>自由相談の紐付け先の案件を選ぶ（得意先 → 案件 → 中の案件の順に並べる）。</summary>
    internal sealed class FreeConsultationLinkDialog : Form
    {
        private readonly ComboBox _projects = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, FormattingEnabled = true };
        public SalesProject? Chosen => (_projects.SelectedItem as ProjectTree.Node)?.Project;

        public FreeConsultationLinkDialog(IReadOnlyList<ProjectTree.Node> projects, string consultationTitle)
        {
            UiStyle.Apply(this);
            Text = "自由相談を案件に紐付ける";
            ClientSize = new Size(720, 230);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; StartPosition = FormStartPosition.CenterParent;
            _projects.Format += (s, e) =>
            {
                if (e.ListItem is ProjectTree.Node node)
                    e.Value = node.Indent + (node.Project.IsClosed ? "【完了】" : "【進行中】") + node.Project.Name
                        + (node.Depth == 0 ? " / " + ProjectTree.CustomerLabel(node.Project) : "");
            };
            _projects.Items.AddRange(projects.Cast<object>().ToArray());
            var ok = UiStyle.CreateButton("この案件に紐付ける…", true, 220);
            var cancel = UiStyle.CreateButton("やめる", false, 120);
            ok.Click += (s, e) =>
            {
                if (Chosen == null) { MessageBox.Show(this, "紐付ける案件を選んでください。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
                DialogResult = DialogResult.OK;
            };
            cancel.DialogResult = DialogResult.Cancel;
            CancelButton = cancel;
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(16) };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.Controls.Add(new Label { Dock = DockStyle.Fill, AutoEllipsis = true, Text = "相談: " + consultationTitle }, 0, 0);
            layout.Controls.Add(new Label { Dock = DockStyle.Fill, Text = "紐付け先の案件" }, 0, 1);
            layout.Controls.Add(_projects, 0, 2);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
            actions.Controls.Add(cancel);
            actions.Controls.Add(ok);
            layout.Controls.Add(actions, 0, 3);
            Controls.Add(layout);
        }
    }
}
