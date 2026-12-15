using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>
    /// 営業案件の確認事項（DECISIONS 12の非AI部分、PROJECT_QUESTIONS.md）。相手に確かめることを並べ、
    /// 誰に・いつまでに・回答・回答日・状態（未回答／回答済み／不要）を残す。案件画面のタブとしてだけ開く。
    /// 消す操作は無い（要らなくなったら「不要」にする）。AI・外部通信なし。
    /// </summary>
    internal sealed class ProjectQuestionsForm : Form, IProjectScopedView
    {
        private readonly AppServices _services;
        private readonly Guid _projectId;
        private readonly CheckBox _onlyOpen = new CheckBox { Text = "未回答だけ表示", AutoSize = true, Margin = new Padding(3, 10, 3, 3) };
        private readonly DataGridView _grid = new DataGridView();
        private readonly Label _status = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };

        private readonly Label _editing = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
        private readonly TextBox _question = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true };
        private readonly TextBox _askTo = new TextBox { Dock = DockStyle.Fill };
        private readonly CheckBox _hasDue = new CheckBox { Text = "期限あり", AutoSize = true, Margin = new Padding(3, 8, 3, 3) };
        private readonly DateTimePicker _due = new DateTimePicker { Format = DateTimePickerFormat.Short, Width = 130 };
        private readonly ComboBox _state = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
        private readonly DateTimePicker _answeredOn = new DateTimePicker { Format = DateTimePickerFormat.Short, Width = 130 };
        private readonly TextBox _answer = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true };
        private readonly Button _save;

        private Font? _bold;
        private ProjectQuestion? _current;
        private bool _loading;
        private bool _reselecting; // 「いいえ」で留まったあと、選択を戻すまでの間は聞き直さない

        private static readonly ProjectQuestionState[] States = { ProjectQuestionState.Open, ProjectQuestionState.Answered, ProjectQuestionState.Dropped };

        public ProjectQuestionsForm(AppServices services, Guid projectId)
        {
            _services = services;
            _projectId = projectId;
            UiStyle.Apply(this);
            Text = "確認事項";
            ClientSize = new Size(1100, 640);

            // 上：一覧、下：入力。案件画面は本体の右側に入るので、狭い幅でも収まるよう上下に分ける。
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(12, 8, 12, 8) };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 290)); // 入力欄（28+54+40+54+40）＋ボタン52＋余白

            var top = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true };
            top.Controls.Add(new Label
            {
                AutoSize = true, Margin = new Padding(3, 10, 16, 3),
                Text = "相手に確かめることと、その回答。期限を過ぎた未回答（▲）はホームにも出る。",
            });
            top.Controls.Add(_onlyOpen);
            top.Controls.Add(Button("読み直す", Reload, 120, false));
            root.Controls.Add(top, 0, 0);

            _grid.Dock = DockStyle.Fill;
            _grid.ReadOnly = true;
            _grid.AllowUserToAddRows = false;
            _grid.AllowUserToDeleteRows = false;
            _grid.AllowUserToResizeRows = false;
            _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _grid.MultiSelect = false;
            _grid.AutoGenerateColumns = false;
            _grid.RowHeadersVisible = false;
            _grid.BackgroundColor = Color.White;
            // 確かめること・回答だけ幅を伸び縮みさせる。全文は下の入力欄で読む。
            _grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(Row.State), HeaderText = "状態", Width = 170 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(Row.Question), HeaderText = "確かめること", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 60, MinimumWidth = 120 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(Row.AskTo), HeaderText = "誰に", Width = 110 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(Row.Due), HeaderText = "回答期限", Width = 96 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(Row.Answer), HeaderText = "回答", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 40, MinimumWidth = 90 });
            _grid.CellFormatting += (s, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex != 0 || !(_grid.Rows[e.RowIndex].DataBoundItem is Row row)) return;
                e.CellStyle.Font = _bold ??= new Font(_grid.Font, FontStyle.Bold);
                if (row.Item.IsOverdue(DateTime.Today)) e.CellStyle.ForeColor = UiStyle.Danger;
                else if (row.Item.State != ProjectQuestionState.Open) e.CellStyle.ForeColor = Color.DimGray;
            };
            root.Controls.Add(_grid, 0, 1);
            root.Controls.Add(_status, 0, 2);

            // 入力欄
            var editor = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 5, Margin = new Padding(0) };
            editor.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
            editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            editor.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 84));
            editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 28)); // 編集中
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 54)); // 確かめること
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 40)); // 誰に・期限
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 54)); // 回答
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 40)); // 状態・回答日
            editor.Controls.Add(_editing, 0, 0); editor.SetColumnSpan(_editing, 4);
            AddLabel(editor, "確かめること", 0, 1); Place(editor, _question, 1, 1, 3);
            AddLabel(editor, "誰に", 0, 2); Place(editor, _askTo, 1, 2, 1);
            var due = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = new Padding(0), WrapContents = false };
            due.Controls.Add(_hasDue); due.Controls.Add(_due);
            AddLabel(editor, "回答期限", 2, 2); Place(editor, due, 3, 2, 1);
            AddLabel(editor, "回答", 0, 3); Place(editor, _answer, 1, 3, 3);
            foreach (var s in States) _state.Items.Add(ProjectQuestion.Label(s));
            AddLabel(editor, "状態", 0, 4); Place(editor, _state, 1, 4, 1);
            _state.Dock = DockStyle.None; _state.Anchor = AnchorStyles.Left;
            AddLabel(editor, "回答日", 2, 4); Place(editor, _answeredOn, 3, 4, 1);
            _answeredOn.Dock = DockStyle.None; _answeredOn.Anchor = AnchorStyles.Left;

            var bottom = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(0) };
            bottom.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            bottom.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            bottom.Controls.Add(editor, 0, 0);
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0) };
            buttons.Controls.Add(Button("新しく追加", AddNew, 150, true));
            _save = Button("変更を保存", SaveCurrent, 150, false);
            buttons.Controls.Add(_save);
            buttons.Controls.Add(Button("入力を空にする", () => { if (ConfirmLeave()) LoadEditor(null); }, 160, false));
            bottom.Controls.Add(buttons, 0, 1);
            root.Controls.Add(bottom, 0, 3);
            Controls.Add(root);

            _hasDue.CheckedChanged += (s, e) => _due.Enabled = _hasDue.Checked;
            _state.SelectedIndexChanged += (s, e) =>
            {
                var answered = SelectedState == ProjectQuestionState.Answered;
                _answeredOn.Enabled = answered;
                if (answered && !_loading && _current?.AnsweredOn == null) _answeredOn.Value = DateTime.Today; // 回答済みにしたら、回答日は今日を初めに入れる
            };
            _onlyOpen.CheckedChanged += (s, e) => Run(Reload);
            _grid.SelectionChanged += (s, e) => { if (!_loading) Run(OpenSelected); };

            LoadEditor(null);
            Reload();
        }

        // 案件画面が案件を決めるので、この画面には案件の選択欄が無い。
        public void LockProject()
        {
        }

        public void RefreshView() => Run(Reload);

        /// <summary>入力を保存せずに離れてよいか。案件の切り替え・左メニューの移動でも呼ばれる。</summary>
        public bool ConfirmLeave()
        {
            if (!IsDirty()) return true;
            return MessageBox.Show(this, "確認事項に保存していない入力があります。入力を捨てて移りますか？", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        private ProjectQuestionState SelectedState => _state.SelectedIndex >= 0 ? States[_state.SelectedIndex] : ProjectQuestionState.Open;

        private void Reload()
        {
            var today = DateTime.Today;
            var all = _services.Db.ListProjectQuestions(_projectId);
            var list = all.Where(q => !_onlyOpen.Checked || q.State == ProjectQuestionState.Open).ToList();
            _loading = true;
            try
            {
                _grid.DataSource = list.Select(q => new Row(q, today)).ToList();
                _grid.ClearSelection();
                var keep = _current == null ? -1 : list.FindIndex(q => q.Id == _current.Id);
                if (keep >= 0) { _grid.Rows[keep].Selected = true; _grid.CurrentCell = _grid.Rows[keep].Cells[1]; }
                else _grid.CurrentCell = null; // 新しい確認事項の入力中は、どの行も選ばない（次に押した行で開けるように）
            }
            finally { _loading = false; }
            var open = all.Count(q => q.State == ProjectQuestionState.Open);
            _status.Text = all.Count == 0
                ? "確認事項はまだありません。下の欄に入れて「新しく追加」を押してください。"
                : "未回答 " + open + "件（▲ 期限超過 " + all.Count(q => q.IsOverdue(today)) + "件）　／　回答済み "
                    + all.Count(q => q.State == ProjectQuestionState.Answered) + "件　／　不要 " + all.Count(q => q.State == ProjectQuestionState.Dropped) + "件";
        }

        private void OpenSelected()
        {
            if (_reselecting || !(_grid.CurrentRow?.DataBoundItem is Row row)) return;
            if (_current != null && row.Item.Id == _current.Id) return;
            _reselecting = true;
            bool leave;
            try { leave = ConfirmLeave(); }
            finally { _reselecting = false; }
            if (!leave)
            {
                // 選択を編集中の確認事項へ戻す。選択が変わる途中で行を選び直すと例外になるので、あとで行う。
                _reselecting = true;
                BeginInvoke((Action)SelectCurrentRow);
                return;
            }
            LoadEditor(_services.Db.GetProjectQuestion(row.Item.Id));
        }

        private void SelectCurrentRow()
        {
            _reselecting = false;
            if (IsDisposed) return;
            _loading = true;
            try
            {
                _grid.ClearSelection();
                var row = _grid.Rows.Cast<DataGridViewRow>().FirstOrDefault(r => _current != null && r.DataBoundItem is Row item && item.Item.Id == _current.Id);
                if (row != null) { row.Selected = true; _grid.CurrentCell = row.Cells[1]; }
                else _grid.CurrentCell = null;
            }
            finally { _loading = false; }
        }

        private void LoadEditor(ProjectQuestion? item)
        {
            _loading = true;
            try
            {
                _current = item;
                _question.Text = (item?.Question ?? "").Replace("\n", "\r\n");
                _askTo.Text = item?.AskTo ?? "";
                _hasDue.Checked = item?.DueDate != null;
                _due.Value = item?.DueDate ?? DateTime.Today.AddDays(7);
                _due.Enabled = _hasDue.Checked;
                _answer.Text = (item?.Answer ?? "").Replace("\n", "\r\n");
                _state.SelectedIndex = Array.IndexOf(States, item?.State ?? ProjectQuestionState.Open);
                _answeredOn.Value = item?.AnsweredOn ?? DateTime.Today;
                _answeredOn.Enabled = SelectedState == ProjectQuestionState.Answered;
                _save.Enabled = item != null;
                _editing.Text = item == null
                    ? "新しい確認事項（入れてから「新しく追加」）"
                    : "編集中：" + item.StateText(DateTime.Today) + "（" + item.UpdatedAt.ToLocalTime().ToString("g") + " に保存）";
            }
            finally { _loading = false; }
        }

        private ProjectQuestionInput ReadEditor() => new ProjectQuestionInput
        {
            Question = _question.Text,
            AskTo = _askTo.Text,
            DueDate = _hasDue.Checked ? _due.Value.Date : (DateTime?)null,
            Answer = _answer.Text,
            AnsweredOn = SelectedState == ProjectQuestionState.Answered ? _answeredOn.Value.Date : (DateTime?)null,
            State = SelectedState,
        };

        private bool IsDirty()
        {
            var input = ReadEditor();
            if (_current == null)
                return input.Question.Trim().Length > 0 || input.AskTo.Trim().Length > 0 || input.Answer.Trim().Length > 0;
            return Clean(input.Question) != _current.Question || input.AskTo.Trim() != _current.AskTo || input.DueDate != _current.DueDate
                || Clean(input.Answer) != _current.Answer || input.State != _current.State
                || (input.State == ProjectQuestionState.Answered && input.AnsweredOn != _current.AnsweredOn);
        }

        private static string Clean(string text) => (text ?? "").Replace("\r\n", "\n").Trim();

        private void AddNew()
        {
            var input = ReadEditor();
            if (_current != null && Clean(input.Question) == _current.Question
                && MessageBox.Show(this, "開いている確認事項と同じ内容で、別の確認事項として追加しますか？\r\n（直すときは「変更を保存」）", Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            var created = _services.Db.AddProjectQuestion(_projectId, input, DateTimeOffset.Now);
            LoadEditor(created);
            Reload();
        }

        private void SaveCurrent()
        {
            var current = _current ?? throw new InvalidOperationException("直す確認事項を一覧で選んでください。新しい確認事項は「新しく追加」で保存する。");
            var saved = _services.Db.UpdateProjectQuestion(current.Id, current.Revision, ReadEditor(), DateTimeOffset.Now);
            LoadEditor(saved);
            Reload();
        }

        private static void AddLabel(TableLayoutPanel panel, string text, int column, int row)
            => panel.Controls.Add(new Label { Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, column, row);

        private static void Place(TableLayoutPanel panel, Control control, int column, int row, int span)
        {
            control.Margin = new Padding(3, 4, 3, 4);
            panel.Controls.Add(control, column, row);
            if (span > 1) panel.SetColumnSpan(control, span);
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
            public Row(ProjectQuestion item, DateTime today)
            {
                Item = item;
                State = item.StateText(today);
            }
            public ProjectQuestion Item { get; }
            public string State { get; }
            public string Question => OneLine(Item.Question);
            public string AskTo => Item.AskTo;
            public string Due => Item.DueDate?.ToString("yyyy/MM/dd") ?? "－";
            public string Answer => Item.State == ProjectQuestionState.Answered && Item.AnsweredOn.HasValue
                ? Item.AnsweredOn.Value.ToString("M/d") + " " + OneLine(Item.Answer) : OneLine(Item.Answer);
            private static string OneLine(string text) => text.Replace("\n", " ");
        }
    }
}
