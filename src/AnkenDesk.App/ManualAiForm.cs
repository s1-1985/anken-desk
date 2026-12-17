using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>
    /// 契約内のChatGPTへ利用者が手動で渡す。アプリからは通信しない。
    /// 左メニューから開いたとき（services あり）は、自由相談として保存し、後から案件に紐付けられる（DECISIONS 22。FREE_CONSULTATION.md）。
    /// </summary>
    internal sealed class ManualAiForm : Form
    {
        private readonly TextBox _question = TextArea();
        private readonly TextBox _context = TextArea();
        private readonly TextBox _preview = TextArea();
        private readonly TextBox _response = TextArea();
        private readonly CheckBox _approved = new CheckBox
        {
            Text = "コピー対象の全文と、この内容を外部へ渡せることを確認した",
            AutoSize = true,
        };
        private readonly TabControl _tabs = new TabControl { Dock = DockStyle.Fill };
        private readonly Button _prepare = UiStyle.CreateButton("確認用の相談文を作る", true, 210);
        private readonly Button _presets = UiStyle.CreateButton("定型文…", false, 115);
        private readonly Button _copy = UiStyle.CreateButton("相談文をコピー", true, 170);
        private readonly Button _save = UiStyle.CreateButton("相談全文をMDに保存", true, 210);
        private readonly Button _archiveSave = UiStyle.CreateButton("この案件に相談を保存", true, 210);
        private readonly Button _freeSave = UiStyle.CreateButton("自由相談として保存", true, 210);
        private readonly Func<ManualAiExchange, string, DateTimeOffset, ConsultationWriteResult>? _archive;
        private readonly string _archiveDestination;
        private readonly AppServices? _services;
        private readonly AnkenDb _db;
        private readonly DataGridView _freeGrid = new DataGridView
        {
            Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
            AutoGenerateColumns = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false,
            RowHeadersVisible = false, AllowUserToResizeRows = false,
        };
        private readonly TextBox _freeView = TextArea();
        private IReadOnlyList<FreeConsultationItem> _freeItems = Array.Empty<FreeConsultationItem>();
        private bool _archived;
        private bool _freeSaved;
        private ManualAiExchange? _exchange;

        public ManualAiForm(AnkenDb db, string initialContext = "",
            Func<ManualAiExchange, string, DateTimeOffset, ConsultationWriteResult>? archive = null, string archiveDestination = "")
            : this(db, initialContext, archive, archiveDestination, null)
        {
        }

        /// <summary>左メニューの「AI相談（手動連携）」。自由相談の保存・一覧・案件への紐付けが使える。</summary>
        public ManualAiForm(AppServices services) : this(services.Db, "", null, "", services)
        {
        }

        private ManualAiForm(AnkenDb db, string initialContext,
            Func<ManualAiExchange, string, DateTimeOffset, ConsultationWriteResult>? archive, string archiveDestination, AppServices? services)
        {
            _archive = archive; _archiveDestination = archiveDestination; _services = services; _db = db;
            if (initialContext == null || initialContext.Length > ManualAiExchange.MaxTextLength) throw new ArgumentException("参考情報は32000文字以内にしてください。");
            _context.Text = initialContext;
            UiStyle.Apply(this);
            Text = "AI相談（手動連携）";
            ClientSize = new Size(940, 700);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(16) };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, archive == null && services == null ? 95 : 130));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.Controls.Add(new Label
            {
                Dock = DockStyle.Fill,
                Text = "AI相談（手動連携）　自動AI接続：無効\r\n"
                    + "確認した相談文を、契約内で利用するChatGPTへ自分で貼り付ける。アプリからの外部通信はない。\r\n"
                    + "業務情報は会社が認めた範囲のみ。回答は提案として扱う。保存前に画面を離れると内容は失われる。"
                    + (archive == null ? "" : "\r\n案件保存先（固定）: " + archiveDestination)
                    + (services == null ? "" : "\r\n「自由相談として保存」すると、あとで「4 保存した自由相談」から案件に紐付けられる。"),
            }, 0, 0);
            layout.Controls.Add(_tabs, 0, 1);
            Controls.Add(layout);

            var input = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5 };
            input.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            input.RowStyles.Add(new RowStyle(SizeType.Percent, 35));
            input.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            input.RowStyles.Add(new RowStyle(SizeType.Percent, 65));
            input.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            input.Controls.Add(Caption("相談内容（必須）"), 0, 0);
            input.Controls.Add(_question, 0, 1);
            input.Controls.Add(Caption("参考情報（任意。必要な範囲だけを貼り付け、資料ID・日時・出所も記入）"), 0, 2);
            input.Controls.Add(_context, 0, 3);
            var inputActions = new FlowLayoutPanel { Dock = DockStyle.Fill };
            _presets.Click += (s, e) => ChoosePromptPreset();
            inputActions.Controls.AddRange(new Control[] { _presets, _prepare });
            input.Controls.Add(inputActions, 0, 4);
            AddTab("1 相談内容", input);

            _preview.ReadOnly = true;
            _copy.Enabled = false;
            _approved.CheckedChanged += (s, e) => _copy.Enabled = _exchange != null && _approved.Checked;
            var edit = UiStyle.CreateButton("相談内容を修正", false, 170);
            edit.Click += (s, e) => EditInput();
            var previewActions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 92 };
            previewActions.Controls.Add(_approved);
            previewActions.SetFlowBreak(_approved, true);
            previewActions.Controls.Add(_copy);
            previewActions.Controls.Add(edit);
            var previewPanel = new Panel { Dock = DockStyle.Fill };
            previewPanel.Controls.Add(_preview);
            previewPanel.Controls.Add(previewActions);
            AddTab("2 コピーする全文を確認", previewPanel);

            _response.ReadOnly = true;
            _save.Enabled = false;
            var responsePanel = new Panel { Dock = DockStyle.Fill };
            var responseActions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 52 };
            responseActions.Controls.Add(_save);
            _archiveSave.Visible = archive != null; _archiveSave.Enabled = false;
            responseActions.Controls.Add(_archiveSave);
            _freeSave.Visible = services != null; _freeSave.Enabled = false;
            responseActions.Controls.Add(_freeSave);
            responsePanel.Controls.Add(_response);
            responsePanel.Controls.Add(responseActions);
            responsePanel.Controls.Add(new Label { Text = "ChatGPTの回答を貼り付ける。内容は自動実行・自動反映されない。", Dock = DockStyle.Top, Height = 35 });
            AddTab("3 回答を貼り付け・保存", responsePanel);

            _prepare.Click += (s, e) => Prepare();
            _copy.Click += (s, e) => Copy();
            _save.Click += (s, e) => SaveTranscript();
            _archiveSave.Click += (s, e) => SaveToProject();
            _freeSave.Click += (s, e) => SaveFree();
            if (services != null) AddFreeTab();
        }

        private void ChoosePromptPreset()
        {
            if (_question.ReadOnly) return;
            try
            {
                using (var dialog = new PromptPresetsForm(_db, _question.Text))
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    var separator = _question.TextLength == 0 ? "" : "\r\n\r\n";
                    if (_question.TextLength + separator.Length + dialog.SelectedText.Length > ManualAiExchange.MaxTextLength)
                        throw new ArgumentException("定型文を追加すると相談内容が32000文字を超えます。入力を短くしてから追加してください。");
                    _question.AppendText(separator + dialog.SelectedText);
                    _question.Focus();
                }
            }
            catch (Exception ex) when (IsStoreError(ex))
            { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        private void Prepare()
        {
            try
            {
                _exchange = new ManualAiExchange(_question.Text, _context.Text, DateTimeOffset.Now);
                _preview.Text = _exchange.Preview;
                _approved.Checked = false;
                _question.ReadOnly = _context.ReadOnly = true;
                _prepare.Enabled = _presets.Enabled = false;
                _tabs.SelectedIndex = 1;
            }
            catch (ArgumentException ex)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private void Copy()
        {
            if (_exchange == null) return;
            try
            {
                Clipboard.SetText(_exchange.TextForCopy(_approved.Checked));
                _response.ReadOnly = _archived || _freeSaved;
                _save.Enabled = true;
                _archiveSave.Enabled = _archive != null && !_archived;
                _freeSave.Enabled = _services != null && !_freeSaved;
                _tabs.SelectedIndex = 2;
            }
            catch (Exception ex) when (ex is ExternalException || ex is InvalidOperationException)
            {
                MessageBox.Show(this, "コピーできなかった。\r\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void EditInput()
        {
            if (_response.TextLength > 0 && MessageBox.Show(this, "相談文を修正すると、現在の回答欄をクリアする。先に必要な内容を保存したか。", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            _exchange = null;
            _archived = false;
            _freeSaved = false;
            _freeSave.Text = "自由相談として保存";
            _approved.Checked = false;
            _copy.Enabled = _save.Enabled = false;
            _archiveSave.Enabled = false;
            _freeSave.Enabled = false;
            _preview.Clear();
            _response.Clear();
            _response.ReadOnly = true;
            _question.ReadOnly = _context.ReadOnly = false;
            _prepare.Enabled = _presets.Enabled = true;
            _tabs.SelectedIndex = 0;
        }

        private void SaveToProject()
        {
            if (_exchange == null || _archive == null) return;
            try
            {
                _exchange.Transcript(_response.Text, DateTimeOffset.Now);
                if (MessageBox.Show(this, "相談全文と回答を次の案件へ保存する。回答は未確認・未承認のまま保持し、保存後は上書きしない。\r\n\r\n"
                    + _archiveDestination, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                var result = _archive(_exchange, _response.Text, DateTimeOffset.Now);
                _archived = true; _archiveSave.Enabled = false; _response.ReadOnly = true;
                MessageBox.Show(this, result.ViewError.Length == 0 ? "案件へ保存した。案件の相談履歴から参照できる。回答の採用・業務への反映は別途判断する。" : result.ViewError,
                    Text, MessageBoxButtons.OK, result.ViewError.Length == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is IOException || ex is InvalidDataException
                || ex is UnauthorizedAccessException || ex is Microsoft.Data.Sqlite.SqliteException)
            { MessageBox.Show(this, "案件への保存を完了できなかった。\r\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        private void SaveFree()
        {
            if (_exchange == null || _services == null || _freeSaved) return;
            try
            {
                _exchange.Transcript(_response.Text, DateTimeOffset.Now);
                if (MessageBox.Show(this, "相談全文と回答を、案件を決めない自由相談として保存する。回答は未確認・未承認のまま保持し、保存後は上書きしない。\r\n"
                    + "あとで「4 保存した自由相談」から案件に紐付けられる。", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                FreeStore().SaveFreeConsultation(_exchange, _response.Text, true, DateTimeOffset.Now);
                _freeSaved = true; _freeSave.Enabled = false; _freeSave.Text = "自由相談に保存済み"; _response.ReadOnly = true;
                MessageBox.Show(this, "自由相談として保存した。回答の採用・業務への反映は別途判断する。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                ReloadFree(_exchange.RequestId.ToString("N"));
            }
            catch (Exception ex) when (IsStoreError(ex))
            { MessageBox.Show(this, "自由相談の保存を完了できなかった。\r\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        private LocalDocumentStore FreeStore()
        {
            var services = _services ?? throw new InvalidOperationException("自由相談はこの画面では保存できません。");
            var workspace = services.WorkspaceRoot;
            if (!Directory.Exists(workspace)) throw new DirectoryNotFoundException("設定された保存ルートがありません。");
            return new LocalDocumentStore(Path.Combine(workspace, "_案件デスク資料"));
        }

        private static bool IsStoreError(Exception ex) => ex is ArgumentException || ex is InvalidOperationException || ex is IOException
            || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is System.Runtime.Serialization.SerializationException
            || ex is Microsoft.Data.Sqlite.SqliteException;

        private void AddFreeTab()
        {
            _freeGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "At", HeaderText = "回答を記録した日時", Width = 150 });
            _freeGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Title", HeaderText = "相談内容", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, MinimumWidth = 160 });
            _freeGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Link", HeaderText = "紐付け先", Width = 240 });
            _freeGrid.SelectionChanged += (s, e) => ShowSelectedFree();
            _freeView.ReadOnly = true;
            var reload = UiStyle.CreateButton("一覧を読み直す", false, 170);
            reload.Click += (s, e) => ReloadFree(SelectedFree()?.Record.RequestId);
            var link = UiStyle.CreateButton("選んだ相談を案件に紐付ける…", true, 270);
            link.Click += (s, e) => LinkSelected();
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
            actions.Controls.Add(link);
            actions.Controls.Add(reload);
            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
            panel.Controls.Add(new Label
            {
                Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft,
                Text = "案件を決めずに保存した相談。紐付けると、その案件の相談履歴に同じ内容で入る（採否の記録もそこで行う）。\r\n紐付けた相談は、外したり別の案件に付け替えたりできない。",
            }, 0, 0);
            panel.Controls.Add(_freeGrid, 0, 1);
            panel.Controls.Add(_freeView, 0, 2);
            panel.Controls.Add(actions, 0, 3);
            AddTab("4 保存した自由相談", panel);
            _tabs.SelectedIndexChanged += (s, e) => { if (_tabs.SelectedIndex == 3) ReloadFree(SelectedFree()?.Record.RequestId); };
        }

        private FreeConsultationItem? SelectedFree()
        {
            var row = _freeGrid.CurrentRow;
            return row == null || row.Index < 0 || row.Index >= _freeItems.Count ? null : _freeItems[row.Index];
        }

        private void ReloadFree(string? selectRequestId)
        {
            string? error = null;
            try { _freeItems = FreeStore().ListFreeConsultations(); }
            catch (Exception ex) when (IsStoreError(ex))
            {
                // 別の窓は出さない（タブを開いただけで止まらないように）。理由は下の欄に出す。
                _freeItems = Array.Empty<FreeConsultationItem>();
                error = "▲ 自由相談の一覧を読めなかった: " + ex.Message;
            }
            _freeGrid.Rows.Clear();
            foreach (var item in _freeItems)
            {
                var at = DateTimeOffset.ParseExact(item.Record.RecordedAt, "O", System.Globalization.CultureInfo.InvariantCulture).ToLocalTime();
                _freeGrid.Rows.Add(at.ToString("yyyy/MM/dd HH:mm", System.Globalization.CultureInfo.InvariantCulture), item.Record.Title,
                    item.IsLinked ? "→ " + item.LinkedProjectName : "－ 未紐付け");
            }
            var index = selectRequestId == null ? -1 : _freeItems.ToList().FindIndex(i => i.Record.RequestId == selectRequestId);
            if (index >= 0) _freeGrid.CurrentCell = _freeGrid.Rows[index].Cells[0];
            ShowSelectedFree();
            if (error != null) _freeView.Text = error;
            else if (_freeItems.Count == 0) _freeView.Text = "保存した自由相談はまだ無い。「3 回答を貼り付け・保存」の「自由相談として保存」で保存できる。";
        }

        private void ShowSelectedFree()
        {
            var item = SelectedFree();
            if (item == null) { _freeView.Clear(); return; }
            try
            {
                _freeView.Text = (item.IsLinked ? "紐付け先: " + item.LinkedProjectName + "\r\n\r\n" : "紐付け先: なし\r\n\r\n")
                    + item.Record.Transcript().Replace("\r\n", "\n").Replace("\n", "\r\n");
            }
            catch (Exception ex) when (IsStoreError(ex)) { _freeView.Text = "全文を表示できない: " + ex.Message; }
        }

        private void LinkSelected()
        {
            var services = _services;
            var item = SelectedFree();
            if (services == null) return;
            if (item == null) { MessageBox.Show(this, "紐付ける相談を選んでください。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (item.IsLinked)
            {
                MessageBox.Show(this, "この相談は既に「" + item.LinkedProjectName + "」に紐付けている。紐付け先は変えられない。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            try
            {
                var projects = ProjectTree.Order(services.Db.ListSalesProjects());
                if (projects.Count == 0) { MessageBox.Show(this, "営業案件がまだ無い。先に案件を作ってください。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
                SalesProject? chosen;
                using (var dialog = new FreeConsultationLinkDialog(projects, item.Record.Title))
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    chosen = dialog.Chosen;
                }
                if (chosen == null) return;
                if (MessageBox.Show(this, "次の案件に、この相談を紐付ける。案件の相談履歴に同じ内容で入る。\r\n紐付けた後は、外したり別の案件に付け替えたりできない。\r\n\r\n"
                    + "案件: " + chosen.Name + "\r\n得意先: " + ProjectTree.CustomerLabel(chosen) + "\r\n相談: " + item.Record.Title,
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                var target = services.Db.GetSalesProject(chosen.Id) ?? throw new InvalidOperationException("紐付け先の案件がありません。読み直してください。");
                var result = FreeStore().LinkFreeConsultation(item.Record.RequestId, target, true);
                MessageBox.Show(this, result.ViewError.Length == 0 ? "紐付けた。案件の相談履歴から参照できる。" : result.ViewError,
                    Text, MessageBoxButtons.OK, result.ViewError.Length == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            }
            catch (Exception ex) when (IsStoreError(ex))
            { MessageBox.Show(this, "紐付けを完了できなかった。\r\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            ReloadFree(item.Record.RequestId);
        }

        private void SaveTranscript()
        {
            if (_exchange == null) return;
            try
            {
                // ファイル選択前に空欄・文字数を検証する。
                _exchange.Transcript(_response.Text, DateTimeOffset.Now);
                using (var dialog = new SaveFileDialog
                {
                    Filter = "Markdown (*.md)|*.md",
                    Title = "相談全文を新しいファイル名で保存",
                    FileName = DateTime.Now.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture)
                        + "　AI手動相談　" + _exchange.RequestId.ToString("N") + ".md",
                    OverwritePrompt = false,
                })
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    ManualAiTranscriptStore.SaveNew(dialog.FileName, _exchange, _response.Text, DateTimeOffset.Now);
                    MessageBox.Show(this, "相談全文を保存した。回答の業務への反映は別途確認が必要だ。", Text);
                }
            }
            catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is UnauthorizedAccessException)
            {
                MessageBox.Show(this, "保存できなかった。別のファイル名・保存先を選んでください。\r\n" + ex.Message,
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void AddTab(string title, Control content)
        {
            var page = new TabPage(title) { Padding = new Padding(8) };
            page.Controls.Add(content);
            _tabs.TabPages.Add(page);
        }

        private static Label Caption(string text) => new Label { Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };

        private static TextBox TextArea() => new TextBox
        {
            Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical,
            Dock = DockStyle.Fill, MaxLength = ManualAiExchange.MaxTextLength,
        };
    }
}
