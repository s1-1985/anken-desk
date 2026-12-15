using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>
    /// 共通知識ライブラリ（DECISIONS 27、KNOWLEDGE_LIBRARY.md）。案件をまたいで使う知識を、分類・題名・本文・出典・有効期限で残す。
    /// 直すと新しい版になり、前の版は「版の履歴」で見られる。消さずに「廃止」にする。
    /// </summary>
    internal sealed class KnowledgeForm : Form, ILeaveConfirm
    {
        private const string AllCategories = "（すべての分類）";

        private readonly AppServices _services;
        private readonly ComboBox _filterCategory = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
        private readonly TextBox _filterWords = new TextBox { Width = 220 };
        private readonly CheckBox _onlyExpiring = new CheckBox { Text = "期限切れ・期限が近いものだけ", AutoSize = true, Margin = new Padding(8, 10, 3, 3) };
        private readonly CheckBox _showArchived = new CheckBox { Text = "廃止も表示", AutoSize = true, Margin = new Padding(8, 10, 3, 3) };
        private readonly DataGridView _grid = new DataGridView();
        private readonly Label _status = new Label { Dock = DockStyle.Fill, AutoEllipsis = true };

        private readonly ComboBox _category = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        private readonly TextBox _title = new TextBox { Dock = DockStyle.Fill };
        private readonly TextBox _body = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true };
        private readonly TextBox _source = new TextBox { Dock = DockStyle.Fill };
        private readonly CheckBox _hasExpiry = new CheckBox { Text = "有効期限あり", AutoSize = true, Margin = new Padding(3, 8, 3, 3) };
        private readonly DateTimePicker _expiry = new DateTimePicker { Format = DateTimePickerFormat.Short, Width = 160 };
        private readonly TextBox _reason = new TextBox { Dock = DockStyle.Fill };
        private readonly Label _editing = new Label { Dock = DockStyle.Fill, AutoEllipsis = true };
        private readonly Button _archive;

        private KnowledgeEntry? _current;
        private bool _loading;
        private bool _reselecting; // 「いいえ」で留まったあと、選択を戻すまでの間は聞き直さない

        public KnowledgeForm(AppServices services)
        {
            _services = services;
            UiStyle.Apply(this);
            Text = "共通知識ライブラリ";
            ClientSize = new Size(1180, 720);

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Padding = new Padding(12) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));

            // 左：探す・一覧
            var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Margin = new Padding(0, 0, 12, 0) };
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            left.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            left.Controls.Add(new Label
            {
                Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(3, 3, 3, 8),
                Text = "案件をまたいで使う知識（取引先・材料・工法・規格・法令・社内規定・調査結果）。直すと新しい版になり、前の版も残る。\r\n有効期限が切れたもの（▲）と30日以内のもの（○）が先に並ぶ。AI・外部通信なし。",
            }, 0, 0);
            var filters = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            _filterCategory.Items.Add(AllCategories);
            _filterCategory.Items.AddRange(KnowledgeEntry.Categories.Cast<object>().ToArray());
            _filterCategory.SelectedIndex = 0;
            filters.Controls.Add(_filterCategory);
            filters.Controls.Add(new Label { Text = "語", AutoSize = true, Margin = new Padding(8, 10, 3, 3) });
            filters.Controls.Add(_filterWords);
            filters.Controls.Add(Button("探す", Reload, 100, false));
            filters.Controls.Add(_onlyExpiring);
            filters.Controls.Add(_showArchived);
            left.Controls.Add(filters, 0, 1);

            _grid.Dock = DockStyle.Fill;
            _grid.ReadOnly = true;
            _grid.AllowUserToAddRows = false;
            _grid.AllowUserToDeleteRows = false;
            _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _grid.MultiSelect = false;
            _grid.AutoGenerateColumns = false;
            _grid.RowHeadersVisible = false;
            _grid.BackgroundColor = Color.White;
            // 題名だけ幅を伸び縮みさせ、ほかは固定幅にする（狭い画面でも版・直した日が見切れないように）。
            foreach (var column in new[] { new[] { "Category", "分類", "80" }, new[] { "Title", "題名", "0" }, new[] { "Expiry", "期限", "95" },
                new[] { "State", "状態", "185" }, new[] { "Revision", "版", "45" }, new[] { "Updated", "直した日", "95" } })
            {
                var width = int.Parse(column[2]);
                _grid.Columns.Add(width == 0
                    ? new DataGridViewTextBoxColumn { DataPropertyName = column[0], HeaderText = column[1], AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, MinimumWidth = 160 }
                    : new DataGridViewTextBoxColumn { DataPropertyName = column[0], HeaderText = column[1], Width = width });
            }
            left.Controls.Add(_grid, 0, 2);
            left.Controls.Add(_status, 0, 3);
            root.Controls.Add(left, 0, 0);

            // 右：中身
            var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 9 };
            right.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
            right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            right.RowStyles.Add(new RowStyle(SizeType.Absolute, 34)); // 編集中
            right.RowStyles.Add(new RowStyle(SizeType.Absolute, 40)); // 分類
            right.RowStyles.Add(new RowStyle(SizeType.Absolute, 40)); // 題名
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // 本文
            right.RowStyles.Add(new RowStyle(SizeType.Absolute, 40)); // 出典
            right.RowStyles.Add(new RowStyle(SizeType.Absolute, 42)); // 期限
            right.RowStyles.Add(new RowStyle(SizeType.Absolute, 40)); // 理由
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // ボタン
            right.RowStyles.Add(new RowStyle(SizeType.Absolute, 4));
            right.Controls.Add(_editing, 0, 0); right.SetColumnSpan(_editing, 2);
            _category.Items.AddRange(KnowledgeEntry.Categories.Cast<object>().ToArray());
            _category.SelectedItem = "その他";
            AddRow(right, 1, "分類", _category);
            AddRow(right, 2, "題名", _title);
            AddRow(right, 3, "本文", _body);
            AddRow(right, 4, "出典", _source);
            var expiry = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = new Padding(0) };
            expiry.Controls.Add(_hasExpiry); expiry.Controls.Add(_expiry);
            expiry.Controls.Add(new Label { Text = "この日まで有効", AutoSize = true, Margin = new Padding(6, 9, 3, 3) });
            AddRow(right, 5, "有効期限", expiry);
            AddRow(right, 6, "直した理由", _reason);
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            buttons.Controls.Add(Button("新しく登録", AddNew, 150, true));
            buttons.Controls.Add(Button("直して保存（新しい版）", Revise, 220, false));
            _archive = Button("廃止にする", ToggleArchived, 140, false);
            buttons.Controls.Add(_archive);
            buttons.Controls.Add(Button("版の履歴…", ShowHistory, 130, false));
            buttons.Controls.Add(Button("入力を空にする", () => { if (ConfirmLeave()) LoadEditor(null); }, 160, false));
            right.Controls.Add(buttons, 0, 7); right.SetColumnSpan(buttons, 2);
            root.Controls.Add(right, 1, 0);
            Controls.Add(root);

            _hasExpiry.CheckedChanged += (s, e) => _expiry.Enabled = _hasExpiry.Checked;
            _expiry.Enabled = false;
            _filterCategory.SelectedIndexChanged += (s, e) => Run(Reload);
            _onlyExpiring.CheckedChanged += (s, e) => Run(Reload);
            _showArchived.CheckedChanged += (s, e) => Run(Reload);
            _filterWords.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Run(Reload); } };
            _grid.SelectionChanged += (s, e) => { if (!_loading) Run(OpenSelected); };

            LoadEditor(null);
            Reload();
        }

        /// <summary>入力を保存せずに離れてよいか。左メニューで別の画面へ移るときにも呼ばれる。</summary>
        public bool ConfirmLeave()
        {
            if (!IsDirty()) return true;
            return MessageBox.Show(this, "保存していない入力があります。入力を捨てて移りますか？", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        private void Reload()
        {
            var category = _filterCategory.SelectedItem as string;
            var today = DateTime.Today;
            var list = _services.Db.ListKnowledge(category == AllCategories ? null : category, _filterWords.Text, _showArchived.Checked, today)
                .Where(k => !_onlyExpiring.Checked || (!k.Archived && k.IsExpiringOrExpired(today)))
                .ToList();
            _loading = true;
            try
            {
                _grid.DataSource = list.Select(k => new Row(k, today)).ToList();
                _grid.ClearSelection();
                var keep = _current == null ? -1 : list.FindIndex(k => k.Id == _current.Id);
                if (keep >= 0) { _grid.Rows[keep].Selected = true; _grid.CurrentCell = _grid.Rows[keep].Cells[1]; }
                else _grid.CurrentCell = null; // 新しい知識の入力中は、どの行も選ばない（次に押した行で開けるように）
            }
            finally { _loading = false; }
            var all = _services.Db.ListKnowledge(null, null, false, today);
            _status.Text = "表示 " + list.Count + "件 / 登録 " + all.Count + "件（廃止を除く）　▲ 期限切れ " + all.Count(k => k.IsExpired(today))
                + "件　○ 30日以内 " + all.Count(k => k.IsExpiringOrExpired(today) && !k.IsExpired(today)) + "件";
        }

        private void OpenSelected()
        {
            if (_reselecting || !(_grid.CurrentRow?.DataBoundItem is Row row)) return;
            if (_current != null && row.Entry.Id == _current.Id) return;
            _reselecting = true;
            bool leave;
            try { leave = ConfirmLeave(); }
            finally { _reselecting = false; }
            if (!leave)
            {
                // 選択を編集中の知識へ戻す。選択が変わる途中で行を選び直すと例外になるので、あとで行う。
                _reselecting = true;
                BeginInvoke((Action)SelectCurrentRow);
                return;
            }
            LoadEditor(_services.Db.GetKnowledge(row.Entry.Id));
        }

        private void SelectCurrentRow()
        {
            _reselecting = false;
            if (IsDisposed) return;
            _loading = true;
            try
            {
                _grid.ClearSelection();
                var row = _grid.Rows.Cast<DataGridViewRow>().FirstOrDefault(r => _current != null && r.DataBoundItem is Row item && item.Entry.Id == _current.Id);
                if (row != null) { row.Selected = true; _grid.CurrentCell = row.Cells[1]; }
                else _grid.CurrentCell = null;
            }
            finally { _loading = false; }
        }

        private void LoadEditor(KnowledgeEntry? entry)
        {
            _current = entry;
            _category.SelectedItem = entry?.Category ?? "その他";
            _title.Text = entry?.Title ?? "";
            _body.Text = (entry?.Body ?? "").Replace("\n", "\r\n");
            _source.Text = entry?.Source ?? "";
            _hasExpiry.Checked = entry?.ValidUntil != null;
            _expiry.Value = entry?.ValidUntil ?? DateTime.Today.AddYears(1);
            _reason.Text = "";
            _archive.Text = entry != null && entry.Archived ? "廃止を戻す" : "廃止にする";
            _editing.Text = entry == null
                ? "新しい知識（「新しく登録」で保存）"
                : "編集中：" + entry.Title + "（版 " + entry.Revision + "、" + entry.UpdatedAt.ToLocalTime().ToString("g") + " に保存" + (entry.Archived ? "、廃止" : "") + "）";
        }

        private KnowledgeInput ReadEditor() => new KnowledgeInput
        {
            Category = _category.SelectedItem as string ?? "",
            Title = _title.Text,
            Body = _body.Text,
            Source = _source.Text,
            SourceReceiptId = _current?.SourceReceiptId ?? "",
            ValidUntil = _hasExpiry.Checked ? _expiry.Value.Date : (DateTime?)null,
            Reason = _reason.Text,
        };

        private bool IsDirty()
        {
            var input = ReadEditor();
            if (_current == null)
                return input.Title.Trim().Length > 0 || input.Body.Trim().Length > 0 || input.Source.Trim().Length > 0;
            return input.Category != _current.Category || input.Title.Trim() != _current.Title
                || input.Body.Replace("\r\n", "\n").TrimEnd() != _current.Body || input.Source.Trim() != _current.Source
                || input.ValidUntil != _current.ValidUntil || input.Reason.Trim().Length > 0;
        }

        private void AddNew()
        {
            var input = ReadEditor();
            if (_current != null && input.Title.Trim() == _current.Title
                && MessageBox.Show(this, "開いている知識と同じ題名で、別の知識として登録しますか？\r\n（直すときは「直して保存（新しい版）」）", Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            input.Reason = "";
            var created = _services.Db.AddKnowledge(input, DateTimeOffset.Now);
            LoadEditor(created);
            Reload();
            _status.Text = "「" + created.Title + "」を登録した。";
        }

        private void Revise()
        {
            var current = _current ?? throw new InvalidOperationException("直す知識を一覧で選んでください。新しい知識は「新しく登録」で保存する。");
            var saved = _services.Db.ReviseKnowledge(current.Id, current.Revision, ReadEditor(), DateTimeOffset.Now);
            var changed = saved.Revision != current.Revision;
            LoadEditor(saved);
            Reload();
            _status.Text = changed ? "版 " + saved.Revision + " として保存した。前の版は「版の履歴」で見られる。" : "前の版と中身が同じなので、版は増やしていない。";
        }

        private void ToggleArchived()
        {
            var current = _current ?? throw new InvalidOperationException("知識を一覧で選んでください。");
            var archive = !current.Archived;
            if (archive && MessageBox.Show(this, "「" + current.Title + "」を廃止にしますか？\r\n消さずに残し、「廃止も表示」で見られる。あとで戻せる。", Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            _services.Db.SetKnowledgeArchived(current.Id, archive);
            LoadEditor(_services.Db.GetKnowledge(current.Id));
            Reload();
        }

        private void ShowHistory()
        {
            var current = _current ?? throw new InvalidOperationException("知識を一覧で選んでください。");
            using (var dialog = new KnowledgeHistoryForm(_services.Db.KnowledgeHistory(current.Id))) dialog.ShowDialog(this);
        }

        private static void AddRow(TableLayoutPanel panel, int row, string label, Control control)
        {
            panel.Controls.Add(new Label { Text = label, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, row);
            control.Margin = new Padding(3, 4, 3, 4);
            panel.Controls.Add(control, 1, row);
        }

        private Button Button(string text, Action action, int width, bool primary)
        { var button = UiStyle.CreateButton(text, primary, width); button.Click += (s, e) => Run(action); return button; }

        private void Run(Action action)
        {
            try { action(); }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is Microsoft.Data.Sqlite.SqliteException)
            { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        private sealed class Row
        {
            public Row(KnowledgeEntry entry, DateTime today)
            {
                Entry = entry;
                State = entry.Archived ? "× 廃止" : entry.ExpiryLabel(today);
            }
            public KnowledgeEntry Entry { get; }
            public string Category => Entry.Category;
            public string Title => Entry.Title;
            public string Expiry => Entry.ValidUntil?.ToString("yyyy/MM/dd") ?? "無期限";
            public string State { get; }
            public int Revision => Entry.Revision;
            public string Updated => Entry.UpdatedAt.ToLocalTime().ToString("yyyy/MM/dd");
        }
    }

    /// <summary>知識の版の履歴。読むだけ。</summary>
    internal sealed class KnowledgeHistoryForm : Form
    {
        public KnowledgeHistoryForm(IReadOnlyList<KnowledgeEntry> history)
        {
            UiStyle.Apply(this);
            Text = "版の履歴";
            ClientSize = new Size(900, 600);
            StartPosition = FormStartPosition.CenterParent;
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(12) };
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 40));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 60));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
            var grid = new DataGridView
            {
                Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false, AutoGenerateColumns = false, BackgroundColor = Color.White,
            };
            foreach (var column in new[] { new[] { "Revision", "版", "30" }, new[] { "Saved", "保存した日時", "90" }, new[] { "Category", "分類", "60" },
                new[] { "Title", "題名", "200" }, new[] { "Expiry", "期限", "80" }, new[] { "Reason", "直した理由", "200" } })
                grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = column[0], HeaderText = column[1], AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = int.Parse(column[2]) });
            var body = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Color.White };
            grid.DataSource = history.Select(h => new
            {
                h.Revision,
                Saved = h.UpdatedAt.ToLocalTime().ToString("g"),
                h.Category,
                h.Title,
                Expiry = h.ValidUntil?.ToString("yyyy/MM/dd") ?? "無期限",
                Reason = h.Revision == 1 ? "（最初の版）" : h.Reason,
                Text = ("出典：" + h.Source + "\n\n" + h.Body).Replace("\n", "\r\n"),
            }).ToList();
            grid.SelectionChanged += (s, e) => body.Text = grid.CurrentRow?.DataBoundItem?.GetType().GetProperty("Text")?.GetValue(grid.CurrentRow.DataBoundItem) as string ?? "";
            layout.Controls.Add(grid, 0, 0);
            layout.Controls.Add(body, 0, 1);
            var close = UiStyle.CreateButton("閉じる", false, 120);
            close.Anchor = AnchorStyles.Right;
            close.Click += (s, e) => Close();
            layout.Controls.Add(close, 0, 2);
            Controls.Add(layout);
        }
    }
}
