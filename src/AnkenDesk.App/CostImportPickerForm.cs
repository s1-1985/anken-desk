using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>品番取込の取込元を選ぶ画面（EstiCompareの「品番取込」の一覧）。</summary>
    internal sealed class CostImportPickerForm : Form
    {
        private readonly ListView _list = new ListView { View = View.Details, FullRowSelect = true, GridLines = true, MultiSelect = false, HideSelection = false };
        private readonly Button _ok;

        public CostImportPickerForm(IReadOnlyList<CostImportSource> sources, string note)
        {
            UiStyle.Apply(this);
            Text = "品番取込";
            ClientSize = new Size(860, 540);
            MinimizeBox = false;

            Controls.Add(new Label { Text = "取り込む見積を選んでください", Font = new Font("BIZ UDPGothic", 15F, FontStyle.Bold), Left = 16, Top = 10, Width = 600, Height = 34 });
            Controls.Add(new Label { Text = note, Left = 16, Top = 48, Width = 828, Height = 48, ForeColor = CostUi.Muted });

            _list.SetBounds(16, 100, 828, 370);
            _list.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            _list.Columns.Add("取込元", 170);
            _list.Columns.Add("品番", 200);
            _list.Columns.Add("保存名・品名", 330);
            _list.Columns.Add("旧単価", 110, HorizontalAlignment.Right);
            foreach (var s in sources)
            {
                _list.Items.Add(new ListViewItem(new[] { s.Group, s.Label, s.SubLabel, s.OldUnitPrice.HasValue ? CostUi.Yen(s.OldUnitPrice.Value) : "" }) { Tag = s });
            }

            _list.SelectedIndexChanged += (s, e) => _ok!.Enabled = _list.SelectedItems.Count == 1;
            _list.DoubleClick += (s, e) => Accept();
            Controls.Add(_list);

            _ok = UiStyle.CreateButton("取り込む", true, 140);
            _ok.SetBounds(16, 484, 140, UiStyle.ButtonHeight);
            _ok.Enabled = false;
            _ok.Click += (s, e) => Accept();
            var cancel = UiStyle.CreateButton("キャンセル", false, 140);
            cancel.SetBounds(704, 484, 140, UiStyle.ButtonHeight);
            cancel.DialogResult = DialogResult.Cancel;
            _ok.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            cancel.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            Controls.Add(_ok);
            Controls.Add(cancel);
            CancelButton = cancel;
        }

        /// <summary>選ばれた取込元。</summary>
        public CostImportSource? Selected { get; private set; }

        private void Accept()
        {
            if (_list.SelectedItems.Count != 1) return;
            Selected = (CostImportSource)_list.SelectedItems[0].Tag;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
