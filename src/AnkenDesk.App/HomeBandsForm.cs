using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>ホームに出す帯を選ぶ（HOME_BANDS.md）。設定画面の「ホームの表示…」から開く。</summary>
    internal sealed class HomeBandsForm : Form
    {
        private readonly List<KeyValuePair<string, CheckBox>> _checks = new List<KeyValuePair<string, CheckBox>>();

        public HomeBandsForm(AppServices services)
        {
            UiStyle.Apply(this);
            Text = "ホームの表示";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            ClientSize = new Size(560, 140 + HomeBands.All.Count * 34);

            Controls.Add(new Label
            {
                Text = "ホームに出す帯を選びます。外した帯は、該当があっても出ません（記録はそのまま残ります）。",
                Left = 16, Top = 16, Width = 528, Height = 48,
            });
            var y = 70;
            foreach (var band in HomeBands.All)
            {
                var check = new CheckBox { Text = band.Value, Left = 16, Top = y, Width = 528, Height = 30, Checked = HomeBands.IsShown(services.Db, band.Key) };
                Controls.Add(check);
                _checks.Add(new KeyValuePair<string, CheckBox>(band.Key, check));
                y += 34;
            }

            var save = UiStyle.CreateButton("保存", true, 120);
            save.Left = 276; save.Top = y + 16;
            save.Click += (s, e) =>
            {
                foreach (var c in _checks) HomeBands.Set(services.Db, c.Key, c.Value.Checked);
                DialogResult = DialogResult.OK;
            };
            var cancel = UiStyle.CreateButton("キャンセル", false, 140);
            cancel.Left = 404; cancel.Top = y + 16;
            cancel.Click += (s, e) => DialogResult = DialogResult.Cancel;
            Controls.Add(save); Controls.Add(cancel);
            AcceptButton = save; CancelButton = cancel;
        }
    }
}
