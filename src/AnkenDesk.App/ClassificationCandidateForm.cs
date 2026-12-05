using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    internal sealed class ClassificationCandidateForm : Form
    {
        public ClassificationCandidate? SelectedCandidate { get; private set; }
        public ClassificationCandidateForm(DocumentReceipt receipt, ClassificationSuggestion suggestion)
        {
            UiStyle.Apply(this); Text = "分類候補の確認"; ClientSize = new Size(820, 650);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 4, ColumnCount = 1, Padding = new Padding(16) };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 65)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
            layout.Controls.Add(new Label { Text = "元ファイル名: " + receipt.OriginalName + "\r\n条件と根拠を確認し、関連先を選んでください。複数候補でも自動では選ばない。", Dock = DockStyle.Fill }, 0, 0);
            var choices = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
            choices.Items.AddRange(suggestion.Candidates.Select(c => (c.Available ? "" : "［適用不可］") + c.ProjectName + " / " + c.Category).Cast<object>().ToArray());
            var proof = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
            var apply = UiStyle.CreateButton("この候補を適用", true, 200);
            choices.SelectedIndexChanged += (s, e) =>
            {
                var c = suggestion.Candidates[choices.SelectedIndex]; apply.Enabled = c.Available;
                proof.Text = "分類先: " + c.ProjectName + " / " + c.Category + "\r\n"
                    + (c.Available ? "" : "案件が完了または存在しないため適用できない。\r\n")
                    + string.Join("\r\n\r\n", c.Rules.Select(r => "規則: " + r.Name + " / 版 " + r.Revision
                        + "\r\n元名に全て含む: " + r.Words + "\r\n拡張子: " + (r.Extension.Length == 0 ? "指定なし" : r.Extension)
                        + "\r\n規則の変更理由: " + r.Reason));
            };
            apply.Click += (s, e) => { SelectedCandidate = suggestion.Candidates[choices.SelectedIndex]; DialogResult = DialogResult.OK; };
            var cancel = UiStyle.CreateButton("キャンセル", false, 150); cancel.Click += (s, e) => DialogResult = DialogResult.Cancel;
            var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft }; footer.Controls.Add(cancel); footer.Controls.Add(apply);
            layout.Controls.Add(choices, 0, 1); layout.Controls.Add(proof, 0, 2); layout.Controls.Add(footer, 0, 3); Controls.Add(layout);
            choices.SelectedIndex = 0; AcceptButton = apply; CancelButton = cancel;
        }
    }
}
