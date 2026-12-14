using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>ホームに出す帯と、その並び順を選ぶ（HOME_BANDS.md）。設定画面の「ホームの表示…」から開く。</summary>
    internal sealed class HomeBandsForm : Form
    {
        private readonly CheckedListBox _list = new CheckedListBox();

        /// <summary>一覧の1行。表示は帯の名前、Keyは設定キー。</summary>
        private sealed class Band
        {
            public Band(string key) { Key = key; }
            public string Key { get; }
            public override string ToString() => HomeBands.Label(Key);
        }

        public HomeBandsForm(AppServices services)
        {
            UiStyle.Apply(this);
            Text = "ホームの表示";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            ClientSize = new Size(640, 330);

            Controls.Add(new Label
            {
                Text = "ホームに出す帯と、上からの並び順を選びます。外した帯は、該当があっても出ません（記録はそのまま残ります）。",
                Left = 16, Top = 16, Width = 608, Height = 48,
            });

            _list.Left = 16; _list.Top = 70; _list.Width = 460; _list.Height = 176;
            _list.CheckOnClick = true;
            _list.IntegralHeight = false;
            foreach (var key in HomeBands.Order(services.Db))
                _list.Items.Add(new Band(key), HomeBands.IsShown(services.Db, key));
            _list.SelectedIndex = 0;
            Controls.Add(_list);

            var up = UiStyle.CreateButton("上へ", false, 132);
            up.Left = 492; up.Top = 70;
            up.Click += (s, e) => MoveSelected(-1);
            var down = UiStyle.CreateButton("下へ", false, 132);
            down.Left = 492; down.Top = 70 + up.Height + 8;
            down.Click += (s, e) => MoveSelected(1);
            Controls.Add(up); Controls.Add(down);

            var save = UiStyle.CreateButton("保存", true, 120);
            save.Left = 356; save.Top = 266;
            save.Click += (s, e) =>
            {
                var keys = new List<string>();
                for (var i = 0; i < _list.Items.Count; i++)
                {
                    var band = (Band)_list.Items[i];
                    keys.Add(band.Key);
                    HomeBands.Set(services.Db, band.Key, _list.GetItemChecked(i));
                }
                HomeBands.SetOrder(services.Db, keys);
                DialogResult = DialogResult.OK;
            };
            var cancel = UiStyle.CreateButton("キャンセル", false, 140);
            cancel.Left = 484; cancel.Top = 266;
            cancel.Click += (s, e) => DialogResult = DialogResult.Cancel;
            Controls.Add(save); Controls.Add(cancel);
            AcceptButton = save; CancelButton = cancel;
        }

        // 選んだ帯を1つ上（-1）か下（+1）へ動かす。チェックの状態も一緒に動かす。
        private void MoveSelected(int step)
        {
            var from = _list.SelectedIndex;
            var to = from + step;
            if (from < 0 || to < 0 || to >= _list.Items.Count) return;
            var item = _list.Items[from];
            var shown = _list.GetItemChecked(from);
            _list.Items.RemoveAt(from);
            _list.Items.Insert(to, item);
            _list.SetItemChecked(to, shown);
            _list.SelectedIndex = to;
        }
    }
}
