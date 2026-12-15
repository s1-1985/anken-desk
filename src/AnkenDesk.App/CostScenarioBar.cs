using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>
    /// 原価見積の画面の上段（見出し・保存状態・保存名・営業案件・メモ・操作ボタン）と、
    /// 保存・開く・保存していない変更の確認。複数Lot・複数品番の画面で共通に使う。
    /// 中身（保存データ）は、画面から関数で受け取る。
    /// </summary>
    internal sealed class CostScenarioBar : Panel
    {
        private readonly AppServices _services;
        private readonly string _kind;
        private readonly string _what;
        private readonly TextBox _name = new TextBox();
        private readonly TextBox _notes = new TextBox();
        private readonly ComboBox _project = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly Label _state = new Label();
        private CostScenario? _scenario;
        private long? _ankenId;
        private readonly CostQuoteLink _quoteLink;
        private bool _binding;
        private int _buttonX = 12;

        /// <param name="kind">保存データの種類（CostScenarioKinds）。</param>
        /// <param name="title">画面の見出し。</param>
        /// <param name="what">確認文での呼び方（例：「複数Lot見積」）。</param>
        public CostScenarioBar(AppServices services, string kind, string title, string what)
        {
            _services = services;
            _kind = kind;
            _what = what;
            Dock = DockStyle.Top;
            Height = 192;
            Padding = new Padding(12, 8, 12, 0);

            Controls.Add(new Label { Text = title, Font = new Font("BIZ UDPGothic", 18F, FontStyle.Bold), Left = 12, Top = 6, Width = 460, Height = 40 });
            _state.SetBounds(480, 14, 760, 28);
            _state.Font = new Font("BIZ UDPGothic", 11F, FontStyle.Bold);
            Controls.Add(_state);

            Controls.Add(new Label { Text = "保存名", Left = 12, Top = 56, Width = 70, Height = 28 });
            _name.SetBounds(84, 52, 260, 30);
            _name.TextChanged += (s, e) => { if (!_binding) MarkDirty(); };
            Controls.Add(_name);
            Controls.Add(new Label { Text = "営業案件", Left = 356, Top = 56, Width = 80, Height = 28 });
            _project.SetBounds(438, 52, 300, 30);
            _project.SelectedIndexChanged += (s, e) => { if (!_binding) MarkDirty(); };
            Controls.Add(_project);
            Controls.Add(new Label { Text = "メモ", Left = 752, Top = 56, Width = 50, Height = 28 });
            _notes.SetBounds(802, 52, 200, 30); // 1366×768で左メニューを広げたときの表示幅（約1050px）に収める
            _notes.TextChanged += (s, e) => { if (!_binding) MarkDirty(); };
            Controls.Add(_notes);
            _quoteLink = new CostQuoteLink(services) { Left = 12, Top = 90 };
            _quoteLink.Changed += (s, e) => OnQuoteLinkChanged();
            Controls.Add(_quoteLink);

            LoadProjects(null);
            SetDirty(false);
        }

        /// <summary>保存データの中身を作る関数（保存のときに呼ぶ）。</summary>
        public Func<CostScenarioData>? DataProvider { get; set; }

        /// <summary>保存名を空で保存するときの候補。</summary>
        public Func<string>? DefaultNameProvider { get; set; }

        /// <summary>保存していない変更があるか。</summary>
        public bool Dirty { get; private set; }

        /// <summary>開いている保存データ（未保存なら null）。</summary>
        public CostScenario? Scenario => _scenario;

        /// <summary>上段に操作ボタンを1つ足す（左から順に並ぶ）。</summary>
        public Button AddButton(string text, bool primary, int width, Action action, string tip)
        {
            var b = UiStyle.CreateButton(text, primary, width);
            b.SetBounds(_buttonX, 138, width, UiStyle.ButtonHeight);
            b.Click += (s, e) => action();
            new ToolTip().SetToolTip(b, tip);
            Controls.Add(b);
            _buttonX += width + 8;
            return b;
        }

        public void MarkDirty() => SetDirty(true);

        public void SetDirty(bool dirty)
        {
            Dirty = dirty;
            if (_scenario == null)
            {
                _state.Text = dirty ? "● 保存していない変更があります　未保存の新しい" + _what : "○ 新しい" + _what + "（まだ保存していません）";
            }
            else
            {
                _state.Text = (dirty ? "● 保存していない変更があります　" : "○ 保存済み　") + "保存データ「" + _scenario.Name + "」（更新 "
                    + _scenario.UpdatedAt.ToLocalTime().ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture) + "）";
            }

            _state.ForeColor = dirty ? UiStyle.Danger : CostUi.Good;
        }

        /// <summary>保存データを開いた状態にする（null なら新規）。名前・メモ・営業案件を表示し、未変更にする。</summary>
        public void Bind(CostScenario? scenario)
        {
            _scenario = scenario;
            SetAnkenLink(scenario?.AnkenId);
            _binding = true;
            try
            {
                _name.Text = scenario?.Name ?? "";
                _notes.Text = scenario?.Notes ?? "";
            }
            finally
            {
                _binding = false;
            }

            LoadProjects(scenario?.ProjectId);
            SetDirty(false);
        }

        /// <summary>新しい保存データのひも付け先（営業案件・見積）を、あらかじめ入れておく（案件画面・見積詳細から作るとき）。未変更のまま。</summary>
        public void PresetLink(Guid? projectId, long? ankenId)
        {
            SetAnkenLink(ankenId);
            LoadProjects(projectId);
            SetDirty(Dirty);
        }

        /// <summary>保存していない変更があれば、保存するかを確かめる。続けてよければ真。</summary>
        public bool ConfirmLeave()
        {
            if (!Dirty) return true;
            var r = MessageBox.Show(FindForm(), _what + "に、保存していない変更があります。保存しますか？\r\n\r\n「はい」保存してから移る／「いいえ」保存せずに移る（変更は消えます）／「キャンセル」この画面に留まる",
                "保存していない変更", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button3);
            if (r == DialogResult.Cancel) return false;
            if (r == DialogResult.Yes) return Save(false);
            return true;
        }

        /// <summary>保存一覧を開き、この種類の保存データを選ばせる。選ばれなければ null。</summary>
        public CostScenario? PickScenario()
        {
            using (var dlg = new CostScenarioLibraryForm(_services, _kind))
            {
                var result = dlg.ShowDialog(FindForm());
                if (_scenario != null && _services.Db.GetCostScenario(_scenario.Id) == null)
                {
                    // 開いていた保存データを一覧で削除した：画面の内容は残し、まだ保存していないものとして扱う。
                    _scenario = null;
                    SetAnkenLink(null);
                    SetDirty(true);
                }

                if (result != DialogResult.OK || dlg.Selected == null) return null;
                if (dlg.Selected.IsDamaged)
                {
                    MessageBox.Show(FindForm(), "この保存データは中身を読めないため、開けません。", "開けない", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return null;
                }

                return dlg.Selected;
            }
        }

        /// <summary>保存する。保存できたら真。</summary>
        public bool Save(bool asNew)
        {
            if (DataProvider == null) return false;
            var name = _name.Text.Trim();
            if (name.Length == 0 || (asNew && _scenario != null && name == _scenario.Name))
            {
                var suggested = name.Length == 0 ? DefaultNameProvider?.Invoke() ?? "" : name + "（コピー）";
                var answer = Prompt(asNew ? "別名で保存" : "保存", "保存名を入力してください。", suggested);
                if (answer == null) return false;
                name = answer;
            }

            try
            {
                var data = DataProvider();
                CostScenario saved = _scenario == null || asNew
                    ? _services.Db.AddCostScenario(_kind, name, _notes.Text, data, SelectedProjectId, _ankenId, DateTimeOffset.Now)
                    : _services.Db.UpdateCostScenario(_scenario.Id, _scenario.Revision, name, _notes.Text, data, SelectedProjectId, _ankenId, DateTimeOffset.Now);
                _scenario = saved;
                SetAnkenLink(saved.AnkenId);
                _binding = true;
                try
                {
                    _name.Text = saved.Name;
                }
                finally
                {
                    _binding = false;
                }

                SetDirty(false);
                return true;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is IOException)
            {
                MessageBox.Show(FindForm(), "保存できませんでした。\r\n" + ex.Message, "保存できない", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
        }

        // ─── 営業案件 ───────────────────────────────────────────────────────
        private sealed class ProjectItem
        {
            public ProjectItem(SalesProject? project) => Project = project;

            public SalesProject? Project { get; }

            public override string ToString() => Project == null ? "（ひも付けない）"
                : (Project.CustomerName.Length > 0 ? Project.CustomerName + "　" : "") + Project.Name + (Project.IsClosed ? "（完了）" : "");
        }

        private void LoadProjects(Guid? selected)
        {
            _binding = true;
            try
            {
                _project.Items.Clear();
                _project.Items.Add(new ProjectItem(null));
                foreach (var p in _services.Db.ListSalesProjects().Where(p => !p.IsClosed || p.Id == selected).OrderBy(p => p.CustomerName).ThenBy(p => p.Name))
                {
                    _project.Items.Add(new ProjectItem(p));
                }

                _project.SelectedIndex = 0;
                if (selected.HasValue)
                {
                    for (var i = 1; i < _project.Items.Count; i++)
                    {
                        if (((ProjectItem)_project.Items[i]).Project!.Id == selected.Value) _project.SelectedIndex = i;
                    }
                }
            }
            finally
            {
                _binding = false;
            }
        }

        // 見積のひも付け（保存すると反映）。表示の欄も合わせる。
        private void SetAnkenLink(long? ankenId)
        {
            _ankenId = ankenId;
            _quoteLink.SetAnken(ankenId);
        }

        // 「見積を選ぶ…」「外す」。選んだ見積が営業案件に入っていて、営業案件の欄が空なら、その案件も入れる。
        private void OnQuoteLinkChanged()
        {
            _ankenId = _quoteLink.AnkenId;
            if (_ankenId.HasValue && _quoteLink.PickedProjectId.HasValue && SelectedProjectId == null) LoadProjects(_quoteLink.PickedProjectId);
            MarkDirty();
        }

        private Guid? SelectedProjectId => (_project.SelectedItem as ProjectItem)?.Project?.Id;

        private string? Prompt(string title, string text, string value) => CostPrompt.Show(FindForm(), title, text, value, "保存", "保存名を入力してください。");
    }

    /// <summary>1行の文字を入れてもらう小さな画面（保存名・工程名など）。</summary>
    internal static class CostPrompt
    {
        /// <summary>入力された文字（前後の空白は除く）。キャンセルなら null。空のままでは閉じない。</summary>
        public static string? Show(IWin32Window? owner, string title, string text, string value, string okText, string emptyMessage)
        {
            using (var f = new Form())
            {
                UiStyle.Apply(f);
                f.Text = title;
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.MinimizeBox = false;
                f.MaximizeBox = false;
                f.StartPosition = FormStartPosition.CenterParent;
                f.ClientSize = new Size(520, 170);
                f.Controls.Add(new Label { Text = text, Left = 16, Top = 16, Width = 480, Height = 26 });
                var box = new TextBox { Left = 16, Top = 50, Width = 488, Text = value };
                f.Controls.Add(box);
                var ok = UiStyle.CreateButton(okText, true, 120);
                ok.SetBounds(254, 110, 120, UiStyle.ButtonHeight);
                ok.DialogResult = DialogResult.OK;
                var cancel = UiStyle.CreateButton("キャンセル", false, 120);
                cancel.SetBounds(384, 110, 120, UiStyle.ButtonHeight);
                cancel.DialogResult = DialogResult.Cancel;
                f.Controls.Add(ok);
                f.Controls.Add(cancel);
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                while (f.ShowDialog(owner) == DialogResult.OK)
                {
                    if (box.Text.Trim().Length > 0) return box.Text.Trim();
                    MessageBox.Show(f, emptyMessage, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }

                return null;
            }
        }
    }
}
