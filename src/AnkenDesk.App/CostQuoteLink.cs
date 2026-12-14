using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>
    /// 原価見積の保存欄の1行：ひも付けた見積（品番）の表示と、「見積を選ぶ…」「外す」。
    /// 選んだ・外しただけでは保存しない（保存すると反映する）。
    /// </summary>
    internal sealed class CostQuoteLink : Panel
    {
        private readonly AppServices _services;
        private readonly Label _text = new Label { Left = 72, Top = 10, Width = 640, Height = 24, AutoEllipsis = true };
        private readonly Button _pick = UiStyle.CreateButton("見積を選ぶ…", false, 150);
        private readonly Button _clear = UiStyle.CreateButton("外す", false, 90);
        private long? _ankenId;

        public CostQuoteLink(AppServices services)
        {
            _services = services;
            Height = UiStyle.ButtonHeight + 4;
            Width = 1000;
            Controls.Add(new Label { Text = "見積", Left = 0, Top = 10, Width = 70, Height = 24 });
            Controls.Add(_text);
            _pick.SetBounds(720, 2, 150, UiStyle.ButtonHeight);
            _pick.Click += (s, e) => Pick();
            new ToolTip().SetToolTip(_pick, "ひも付ける見積（品番）を一覧から選びます。保存すると、その見積の「原価見積」タブに出ます。");
            Controls.Add(_pick);
            _clear.SetBounds(878, 2, 90, UiStyle.ButtonHeight);
            _clear.Click += (s, e) =>
            {
                if (!_ankenId.HasValue) return;
                SetAnken(null);
                Changed?.Invoke(this, EventArgs.Empty);
            };
            new ToolTip().SetToolTip(_clear, "見積へのひも付けを外します（保存すると反映します）。");
            Controls.Add(_clear);
            ShowLink(null);
        }

        /// <summary>見積を選んだ・外したとき（保存していない変更になる）。</summary>
        public event EventHandler? Changed;

        /// <summary>見積を選んだとき、その見積が入っている営業案件（無ければ null）。営業案件の欄が空なら入れるのに使う。</summary>
        public Guid? PickedProjectId { get; private set; }

        public long? AnkenId => _ankenId;

        /// <summary>表示を合わせる（Changed は起こさない）。</summary>
        public void SetAnken(long? ankenId)
        {
            _ankenId = ankenId;
            ShowLink(ankenId.HasValue ? _services.Db.GetAnken(ankenId.Value) : null);
        }

        private void ShowLink(AnkenRecord? a)
        {
            if (_ankenId.HasValue && a == null)
            {
                _text.Text = "▲ ひも付けた見積が見つかりません（削除された可能性があります）";
                _text.ForeColor = UiStyle.Danger;
            }
            else
            {
                _text.Text = a == null ? "（ひも付けない）" : "品番 " + a.PartNumber + "　" + a.PartName + "　／ " + a.ClientName + "　／ 依頼 " + a.RequestDate.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);
                _text.ForeColor = UiStyle.Text;
            }

            _clear.Enabled = _ankenId.HasValue;
        }

        private void Pick()
        {
            using (var dlg = new QuotePickForm(_services, _ankenId))
            {
                if (dlg.ShowDialog(FindForm()) != DialogResult.OK || dlg.Selected == null) return;
                if (dlg.Selected.Id == _ankenId) return;
                PickedProjectId = _services.Db.ListQuoteProjectLinks().TryGetValue(dlg.Selected.Id, out var p) ? p : (Guid?)null;
                SetAnken(dlg.Selected.Id);
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>見積（品番）を1つ選ぶ。品番・品名・得意先で絞り込める。</summary>
    internal sealed class QuotePickForm : Form
    {
        private readonly List<AnkenRecord> _all;
        private readonly TextBox _filter = new TextBox();
        private readonly ListView _list = new ListView { View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false };
        private readonly long? _current;

        public QuotePickForm(AppServices services, long? current)
        {
            _current = current;
            _all = services.Db.ListAnkens().OrderByDescending(a => a.RequestDate).ThenBy(a => a.PartNumber).ToList();
            UiStyle.Apply(this);
            Text = "ひも付ける見積を選ぶ";
            ClientSize = new Size(900, 560);
            StartPosition = FormStartPosition.CenterParent;

            Controls.Add(new Label { Text = "絞り込み（品番・品名・得意先）", Left = 16, Top = 18, Width = 250, Height = 24 });
            _filter.SetBounds(270, 14, 360, 30);
            _filter.TextChanged += (s, e) => Fill();
            Controls.Add(_filter);

            _list.SetBounds(16, 58, 868, 420);
            _list.Columns.Add("品番", 170);
            _list.Columns.Add("品名", 230);
            _list.Columns.Add("得意先・種別", 220);
            _list.Columns.Add("依頼日", 110);
            _list.Columns.Add("状態", 110);
            _list.DoubleClick += (s, e) => Accept();
            Controls.Add(_list);

            var ok = UiStyle.CreateButton("この見積にひも付ける", true, 230);
            ok.SetBounds(510, 500, 230, UiStyle.ButtonHeight);
            ok.Click += (s, e) => Accept();
            var cancel = UiStyle.CreateButton("キャンセル", false, 130);
            cancel.SetBounds(754, 500, 130, UiStyle.ButtonHeight);
            cancel.Click += (s, e) => DialogResult = DialogResult.Cancel;
            Controls.AddRange(new Control[] { ok, cancel });
            AcceptButton = ok;
            CancelButton = cancel;
            Fill();
        }

        public AnkenRecord? Selected { get; private set; }

        private void Fill()
        {
            var q = _filter.Text.Trim();
            _list.BeginUpdate();
            try
            {
                _list.Items.Clear();
                foreach (var a in _all.Where(a => q.Length == 0
                    || a.PartNumber.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                    || a.PartName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                    || a.ClientName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    var item = new ListViewItem(a.PartNumber) { Tag = a };
                    item.SubItems.Add(a.PartName);
                    item.SubItems.Add(a.ClientName);
                    item.SubItems.Add(a.RequestDate.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture));
                    item.SubItems.Add(a.Status);
                    _list.Items.Add(item);
                    if (a.Id == _current) item.Selected = true;
                }

                if (_list.SelectedItems.Count == 0 && _list.Items.Count > 0) _list.Items[0].Selected = true;
                if (_list.SelectedItems.Count > 0) _list.SelectedItems[0].EnsureVisible();
            }
            finally
            {
                _list.EndUpdate();
            }
        }

        private void Accept()
        {
            if (_list.SelectedItems.Count != 1) return;
            Selected = (AnkenRecord)_list.SelectedItems[0].Tag;
            DialogResult = DialogResult.OK;
        }
    }
}
