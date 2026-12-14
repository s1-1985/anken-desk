using System.Drawing;
using System.Windows.Forms;

namespace AnkenDesk.App
{
    /// <summary>
    /// 戦略・制約を書き換えた（または消した）ときに、保存の前に理由を尋ねる（DECISIONS.md 21）。
    /// 理由は空でも保存できる。「やめる」なら保存しない（入力は画面に残る）。
    /// </summary>
    internal sealed class PolicyReasonDialog : Form
    {
        private readonly TextBox _reason = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, MaxLength = 8000 };

        public PolicyReasonDialog(string projectName, string changedFields)
        {
            UiStyle.Apply(this);
            Text = "方針を変えた理由";
            ClientSize = new Size(680, 360);
            MinimumSize = new Size(520, 320);
            StartPosition = FormStartPosition.CenterParent;
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 3 };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
            root.Controls.Add(new Label
            {
                Dock = DockStyle.Fill,
                Text = "案件：" + projectName + "\r\n書き換えた欄：" + changedFields
                    + "\r\nなぜ変えたかを書いてください（空でも保存できます）。前の内容と理由は「方針の変更履歴」に残ります。",
            }, 0, 0);
            root.Controls.Add(_reason, 0, 1);
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 8, 0, 0) };
            var cancel = UiStyle.CreateButton("やめる", false, 140);
            cancel.DialogResult = DialogResult.Cancel;
            var ok = UiStyle.CreateButton("この理由で保存", true, 190);
            ok.DialogResult = DialogResult.OK;
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(ok);
            root.Controls.Add(buttons, 0, 2);
            Controls.Add(root);
            AcceptButton = null; // 複数行の入力でEnterを使えるようにする
            CancelButton = cancel;
        }

        public string Reason => _reason.Text;
    }
}
