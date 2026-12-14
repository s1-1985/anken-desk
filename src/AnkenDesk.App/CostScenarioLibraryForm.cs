using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>
    /// 保存した原価見積の一覧（EstiCompareの ScenarioLibrary）。種類ごとのタブ・検索・開く・削除。
    /// 開けるのは、呼び出した画面の種類だけ。
    /// </summary>
    internal sealed class CostScenarioLibraryForm : Form
    {
        private readonly AppServices _services;
        private readonly string _openKind;
        private readonly TabControl _tabs = new TabControl();
        private readonly TextBox _search = new TextBox();
        private readonly ListView _list = new ListView { View = View.Details, FullRowSelect = true, GridLines = true, MultiSelect = false, HideSelection = false };
        private readonly Label _hint = new Label();
        private readonly Button _open;
        private readonly Button _delete;

        public CostScenarioLibraryForm(AppServices services, string openKind)
        {
            _services = services;
            _openKind = openKind;
            UiStyle.Apply(this);
            Text = "保存した原価見積";
            ClientSize = new Size(980, 600);
            MinimizeBox = false;

            Controls.Add(new Label { Text = "保存した原価見積", Font = new Font("BIZ UDPGothic", 16F, FontStyle.Bold), Left = 16, Top = 10, Width = 400, Height = 36 });
            Controls.Add(new Label { Text = "検索（保存名・品番・品名・メモ）", Left = 16, Top = 58, Width = 260, Height = 26 });
            _search.SetBounds(280, 54, 360, 30);
            _search.TextChanged += (s, e) => Reload();
            Controls.Add(_search);

            foreach (var kind in CostScenarioKinds.All)
            {
                _tabs.TabPages.Add(new TabPage(CostScenarioKinds.Label(kind)) { Tag = kind });
            }

            _tabs.SetBounds(16, 96, 948, 36);
            _tabs.SelectedIndexChanged += (s, e) => Reload();
            Controls.Add(_tabs);

            _list.SetBounds(16, 134, 948, 340);
            _list.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            _list.Columns.Add("保存名", 300);
            _list.Columns.Add("品番", 170);
            _list.Columns.Add("補足", 200);
            _list.Columns.Add("更新", 150);
            _list.Columns.Add("状態", 100);
            _list.SelectedIndexChanged += (s, e) => UpdateButtons();
            _list.DoubleClick += (s, e) => OpenSelected();
            Controls.Add(_list);

            _hint.SetBounds(16, 482, 948, 48);
            _hint.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            _hint.ForeColor = CostUi.Muted;
            Controls.Add(_hint);

            _open = UiStyle.CreateButton("開く", true, 140);
            _open.SetBounds(16, 540, 140, UiStyle.ButtonHeight);
            _open.Click += (s, e) => OpenSelected();
            _delete = UiStyle.CreateButton("削除…", false, 140);
            _delete.SetBounds(166, 540, 140, UiStyle.ButtonHeight);
            _delete.ForeColor = UiStyle.Danger;
            _delete.Click += (s, e) => DeleteSelected();
            var close = UiStyle.CreateButton("閉じる", false, 140);
            close.SetBounds(824, 540, 140, UiStyle.ButtonHeight);
            close.DialogResult = DialogResult.Cancel;
            foreach (var b in new[] { _open, _delete, close })
            {
                b.Anchor = AnchorStyles.Bottom | (b == close ? AnchorStyles.Right : AnchorStyles.Left);
                Controls.Add(b);
            }

            CancelButton = close;
            var start = CostScenarioKinds.All.ToList().IndexOf(openKind);
            _tabs.SelectedIndex = start < 0 ? 0 : start;
            Reload();
        }

        /// <summary>「開く」で選ばれた保存データ。</summary>
        public CostScenario? Selected { get; private set; }

        private string CurrentKind => (string)_tabs.SelectedTab.Tag;

        private void Reload()
        {
            var all = _services.Db.ListCostScenarios();
            for (var i = 0; i < _tabs.TabPages.Count; i++)
            {
                var kind = (string)_tabs.TabPages[i].Tag;
                _tabs.TabPages[i].Text = CostScenarioKinds.Label(kind) + "（" + all.Count(s => s.Kind == kind) + "件）";
            }

            var rows = all.Where(s => s.Kind == CurrentKind && s.Matches(_search.Text)).ToList();
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (var s in rows)
            {
                var state = s.IsDamaged ? "▲ 開けない" : s.Kind == _openKind ? "" : "この画面では開けない";
                _list.Items.Add(new ListViewItem(new[]
                {
                    s.Name, s.PartNumber, s.IsDamaged ? "" : s.Data.SubInfo(s.Kind), s.UpdatedAt.ToLocalTime().ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture), state,
                })
                { Tag = s });
            }

            _list.EndUpdate();
            _hint.Text = rows.Count == 0
                ? (all.Count(s => s.Kind == CurrentKind) == 0 ? "まだ保存がありません。" : "検索に合う保存がありません。")
                : CurrentKind == _openKind ? "行をダブルクリックするか、選んで「開く」を押します。"
                : ScreenName(CurrentKind) is string screen
                    ? "「" + CostScenarioKinds.Label(CurrentKind) + "」は、左メニュー「" + screen + "」の画面で開いてください（削除はここでもできます）。"
                    : "「" + CostScenarioKinds.Label(CurrentKind) + "」の画面はまだ作っていないため、開けません（削除はできます）。";
            UpdateButtons();
        }

        /// <summary>その種類を開ける画面（左メニューの名前）。まだ無ければ null。</summary>
        private static string? ScreenName(string kind) =>
            kind == CostScenarioKinds.Compare ? "見積の新旧比較（原価内訳）"
            : kind == CostScenarioKinds.MultiLot ? "複数Lot見積（数量別の単価）"
            : kind == CostScenarioKinds.Batch ? "複数品番同時比較（一斉改定）"
            : null;

        private CostScenario? Current => _list.SelectedItems.Count == 1 ? _list.SelectedItems[0].Tag as CostScenario : null;

        private void UpdateButtons()
        {
            var s = Current;
            _open.Enabled = s != null && !s.IsDamaged && s.Kind == _openKind;
            _delete.Enabled = s != null;
        }

        private void OpenSelected()
        {
            var s = Current;
            if (s == null || s.IsDamaged || s.Kind != _openKind) return;
            Selected = s;
            DialogResult = DialogResult.OK;
            Close();
        }

        private void DeleteSelected()
        {
            var s = Current;
            if (s == null) return;
            var ok = MessageBox.Show(this, "保存データ「" + s.Name + "」を削除します。\r\n削除すると元に戻せません（データ一式の控えから復元する場合を除く）。削除しますか？",
                "削除の確認", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (ok != DialogResult.Yes) return;
            try
            {
                _services.Db.DeleteCostScenario(s.Id, s.Revision);
            }
            catch (InvalidOperationException ex)
            {
                MessageBox.Show(this, ex.Message, "削除できない", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            Reload();
        }
    }
}
