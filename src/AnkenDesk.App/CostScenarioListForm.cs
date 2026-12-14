using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>原価見積の画面（新旧比較・複数Lot・複数品番）を、案件画面・見積詳細から開くための口。</summary>
    internal interface ICostScenarioView
    {
        /// <summary>保存データを開く。種類が違う・中身が読めないときは偽（何も変えない）。</summary>
        bool OpenSaved(CostScenario scenario);

        /// <summary>白紙の原価見積に、ひも付け先（営業案件・見積）と品番・品名を入れておく。未保存・未変更のまま。</summary>
        void PresetNew(CostOrigin origin);
    }

    /// <summary>原価見積をどこから開いたか（営業案件か、見積＝品番か）。新しく作るときのひも付け先と、戻り先の表示に使う。</summary>
    internal sealed class CostOrigin
    {
        private CostOrigin(Guid? projectId, long? ankenId, string partNumber, string partName, string backText, string description)
        {
            ProjectId = projectId;
            AnkenId = ankenId;
            PartNumber = partNumber;
            PartName = partName;
            BackText = backText;
            Description = description;
        }

        /// <summary>新しく作るときに選んでおく営業案件。</summary>
        public Guid? ProjectId { get; }

        /// <summary>見積詳細から開いたときの見積。null なら営業案件から。</summary>
        public long? AnkenId { get; }

        public string PartNumber { get; }

        public string PartName { get; }

        /// <summary>戻るボタンの文字。</summary>
        public string BackText { get; }

        /// <summary>戻るボタンの横に出す説明。</summary>
        public string Description { get; }

        public static CostOrigin ForProject(Guid projectId, string projectName) =>
            new CostOrigin(projectId, null, "", "", "← 案件画面へ戻る", "営業案件「" + projectName + "」の原価見積として開いています。");

        /// <summary>見積（品番）から。見積が営業案件に入っていれば、その案件も選んでおく。</summary>
        public static CostOrigin ForQuote(AnkenRecord quote, Guid? projectId) =>
            new CostOrigin(projectId, quote.Id, quote.PartNumber.Trim(), quote.PartName.Trim(), "← 見積に戻る",
                "見積「" + quote.PartNumber.Trim() + "（" + quote.ClientName + "）」の原価見積として開いています。保存すると、この見積にひも付きます。");
    }

    /// <summary>
    /// 原価見積の一覧（案件画面の「原価見積」タブと、見積詳細の「原価見積」タブ）。ひも付いた原価見積（新旧比較・複数Lot・複数品番）を並べ、
    /// その種類の画面で開く・新しく作る。中身の編集・保存・削除は、それぞれの画面と保存一覧で行う。
    /// </summary>
    internal sealed class CostScenarioListForm : Form, IProjectScopedView
    {
        private readonly AppServices _services;
        private readonly CostOrigin _origin;
        private readonly ListView _list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false };
        private readonly Label _empty = new Label { Dock = DockStyle.Top, Height = 34, Padding = new Padding(4, 8, 0, 0), ForeColor = Color.FromArgb(90, 96, 100) };
        private readonly Button _open = UiStyle.CreateButton("開く", true, 120);

        public CostScenarioListForm(AppServices services, CostOrigin origin)
        {
            _services = services;
            _origin = origin;
            UiStyle.Apply(this);
            Text = "原価見積";
            ClientSize = new Size(1100, 640);

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(12) };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.Controls.Add(new Label
            {
                Dock = DockStyle.Fill,
                Text = IsQuote
                    ? "この見積（品番）にひも付けた原価見積です。「作る」で始めると、品番・品名が入った状態で開き、保存するとこの見積にひも付きます。開いた画面で「" + _origin.BackText + "」を押すと、ここに戻ります。"
                    : "この営業案件にひも付けた原価見積です（保存のときに「営業案件」で選んだもの、と、この案件の見積にひも付けたもの）。開いた画面で「" + _origin.BackText + "」を押すと、ここに戻ります。",
            }, 0, 0);

            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Padding = new Padding(0, 4, 0, 0) };
            _open.Click += (s, e) => OpenSelected();
            buttons.Controls.Add(_open);
            var target = IsQuote ? "この品番の" : "この営業案件で";
            void AddNew(string text, string kind, int width, string what)
            {
                var b = UiStyle.CreateButton(text, false, width);
                b.Click += (s, e) => _services.NavigateToNewCostScenario?.Invoke(kind, _origin);
                new ToolTip().SetToolTip(b, target + "、新しい" + what + "を始めます（保存するまでは記録されません）。");
                buttons.Controls.Add(b);
            }

            AddNew("新旧比較を作る", CostScenarioKinds.Compare, 170, "見積の新旧比較（原価内訳）");
            AddNew("複数Lot見積を作る", CostScenarioKinds.MultiLot, 180, "複数Lot見積（数量別の単価）");
            AddNew("複数品番同時比較を作る", CostScenarioKinds.Batch, 220, "複数品番同時比較（一斉改定）");
            root.Controls.Add(buttons, 0, 1);

            var listHost = new Panel { Dock = DockStyle.Fill };
            _list.Columns.Add("種類", 150);
            _list.Columns.Add("保存名", 280);
            _list.Columns.Add("品番", 140);
            _list.Columns.Add("内容", 170);
            _list.Columns.Add("ひも付け", 150);
            _list.Columns.Add("更新", 150);
            _list.DoubleClick += (s, e) => OpenSelected();
            _list.KeyDown += (s, e) =>
            {
                if (e.KeyCode != Keys.Enter) return;
                e.Handled = true;
                OpenSelected();
            };
            _list.SelectedIndexChanged += (s, e) => UpdateButtons();
            listHost.Controls.Add(_list);
            listHost.Controls.Add(_empty);
            root.Controls.Add(listHost, 0, 2);
            Controls.Add(root);

            Reload();
        }

        private bool IsQuote => _origin.AnkenId.HasValue;

        public void LockProject()
        {
            // 案件の選択欄を持たない（案件画面・見積詳細が対象を決める）。
        }

        public bool ConfirmLeave() => true; // 一覧だけで、入力欄は無い

        public void RefreshView() => Reload();

        private CostScenario? Current => _list.SelectedItems.Count == 1 ? _list.SelectedItems[0].Tag as CostScenario : null;

        private IReadOnlyList<CostScenario> LoadItems() =>
            IsQuote ? _services.Db.ListCostScenariosForAnken(_origin.AnkenId!.Value)
            : _origin.ProjectId.HasValue ? _services.Db.ListCostScenariosForProject(_origin.ProjectId.Value)
            : new List<CostScenario>();

        private string LinkText(CostScenario s) =>
            IsQuote ? (s.ProjectId.HasValue ? "この見積・営業案件" : "この見積")
            : s.ProjectId == _origin.ProjectId ? "この案件" : "この案件の見積";

        private void Reload()
        {
            var keep = Current?.Id;
            var items = LoadItems();
            _list.BeginUpdate();
            try
            {
                _list.Items.Clear();
                foreach (var s in items)
                {
                    var item = new ListViewItem(CostScenarioKinds.Label(s.Kind) + (s.CanOpen ? "" : "（▲ 開けない）")) { Tag = s };
                    item.SubItems.Add(s.Name);
                    item.SubItems.Add(s.PartNumber);
                    item.SubItems.Add(s.IsDamaged ? "中身を読めない" : s.Data.SubInfo(s.Kind));
                    item.SubItems.Add(LinkText(s));
                    item.SubItems.Add(s.UpdatedAt.ToLocalTime().ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture));
                    if (!s.CanOpen) item.ForeColor = Color.FromArgb(150, 60, 40);
                    _list.Items.Add(item);
                    if (s.Id == keep) item.Selected = true;
                }

                if (_list.SelectedItems.Count == 0 && _list.Items.Count > 0) _list.Items[0].Selected = true;
            }
            finally
            {
                _list.EndUpdate();
            }

            _empty.Text = items.Count > 0 ? items.Count + "件"
                : IsQuote ? "この見積にひも付けた原価見積は、まだありません。上のボタンで作ると、保存したときにこの見積にひも付きます。"
                : "この営業案件にひも付けた原価見積は、まだありません。上のボタンで作るか、原価見積の画面で保存するときに「営業案件」でこの案件を選んでください。";
            UpdateButtons();
        }

        private void UpdateButtons() => _open.Enabled = Current != null;

        private void OpenSelected()
        {
            var s = Current;
            if (s == null) return;
            var latest = _services.Db.GetCostScenario(s.Id);
            if (latest == null)
            {
                MessageBox.Show(this, "この保存データは、もうありません（削除された可能性があります）。一覧を読み直します。", "開けない", MessageBoxButtons.OK, MessageBoxIcon.Information);
                Reload();
                return;
            }

            if (!latest.CanOpen)
            {
                MessageBox.Show(this, "この保存データは中身を読めないため、開けません。削除は、その種類の画面の「保存一覧から開く…」でできます。", "開けない", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _services.NavigateToCostScenario?.Invoke(latest, _origin);
        }
    }

    /// <summary>
    /// 案件画面・見積詳細から開いた原価見積の画面の上に、戻るボタンの帯を付ける。
    /// 戻るときは、保存していない変更を確かめてから画面を閉じる（閉じると、本体がひとつ前の画面へ戻す）。
    /// </summary>
    internal static class CostReturnStrip
    {
        public static void Attach(Form view, CostOrigin origin)
        {
            var strip = new Panel { Dock = DockStyle.Top, Height = UiStyle.ButtonHeight + 12, BackColor = Color.FromArgb(232, 240, 244), Padding = new Padding(12, 6, 12, 6) };
            var back = UiStyle.CreateButton(origin.BackText, false, 190);
            back.SetBounds(12, 6, 190, UiStyle.ButtonHeight);
            back.Click += (s, e) =>
            {
                if (view is ILeaveConfirm guard && !guard.ConfirmLeave()) return; // 「キャンセル」ならこの画面に留まる
                view.Close();
            };
            strip.Controls.Add(back);
            strip.Controls.Add(new Label
            {
                Text = origin.Description,
                Left = 214,
                Top = 15,
                Width = 1000,
                Height = 24,
                AutoEllipsis = true,
            });
            view.Controls.Add(strip); // 最後に足したものが一番上に並ぶ
        }
    }
}
