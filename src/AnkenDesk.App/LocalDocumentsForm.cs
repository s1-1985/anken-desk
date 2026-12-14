using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    internal sealed class LocalDocumentsForm : Form, IProjectScopedView
    {
        private readonly AppServices _services;
        private readonly DataGridView _grid = new DataGridView { Dock = DockStyle.Fill, AutoGenerateColumns = false, ReadOnly = true,
            AllowUserToAddRows = false, AllowUserToDeleteRows = false, MultiSelect = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect, RowHeadersVisible = false };
        private readonly ComboBox _project = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300, DisplayMember = "Name" };
        private readonly ComboBox _category = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
        private readonly CheckBox _onlyUnassigned = new CheckBox { Text = "未分類のみ", AutoSize = true, Checked = true };
        private readonly Label _status = new Label { Dock = DockStyle.Fill };
        private readonly TextBox _reason = new TextBox { Width = 300, MaxLength = 2000 };
        private readonly TextBox _search = new TextBox { Width = 200 };
        private Dictionary<string, string>? _bodyMatches;
        private List<ReceiptRow> _rows = new List<ReceiptRow>();
        private readonly string? _scope; // 案件画面の中で開いたときの営業案件（保管庫の関連付けの表記）
        private string StoreRoot => Path.Combine(_services.WorkspaceRoot, "_案件デスク資料");

        /// <param name="projectScoped">真なら、案件画面の「資料」として、その案件に関連付けた資料を表示する。「未分類だけを表示」で、関連付ける資料を探せる。</param>
        public LocalDocumentsForm(AppServices services, Guid? initialProject = null, bool projectScoped = false)
        {
            if (projectScoped && initialProject.HasValue)
            {
                _scope = initialProject.Value.ToString("N");
                _onlyUnassigned.Checked = false;
                _onlyUnassigned.Text = "未分類だけを表示（この案件へ関連付ける資料を探す）";
            }

            _services = services;
            UiStyle.Apply(this);
            Text = "資料・未分類";
            ClientSize = new Size(1080, 760);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(16) };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 70));
            // ボタンの行と分類の行は、中身の折り返しに合わせた高さにする（固定の高さだと、広い画面では空きが出て、狭い画面ではスクロールバーが出ていた）
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
            var drop = new Label { Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle,
                Text = "ここへファイルをドロップ、または「ファイルを取り込む」で原本をコピーする。\r\n同じ内容は原本を共用し、受領履歴は別に残す。元ファイルは変更しない。メールは案件画面の「メール」タブでも取り込める。" };
            layout.Controls.Add(drop, 0, 0);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            actions.Controls.Add(Button("ファイルを取り込む", Browse, 190));
            if (_scope != null) actions.Controls.Add(Button("案件のフォルダから取り込む…", ImportFromProjectFolder, 260)); // PROJECT_FOLDER_INTAKE.md
            actions.Controls.Add(Button("読み直す", Reload, 120));
            actions.Controls.Add(Button("中断処理・整合性を確認", Recover, 230));
            actions.Controls.Add(_onlyUnassigned);
            actions.Controls.Add(new Label { Text = "絞り込み", AutoSize = true }); actions.Controls.Add(_search);
            actions.Controls.Add(Button("ローカル本文検索", SearchBody, 180));
            layout.Controls.Add(actions, 0, 1);
            var classification = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(3, 3, 3, 8) };
            classification.Controls.Add(new Label { Text = "関連先・分類", AutoSize = true });
            classification.Controls.Add(_project);
            _category.Items.AddRange(LocalDocumentStore.Categories.Cast<object>().ToArray()); _category.SelectedItem = "図面・仕様書";
            classification.Controls.Add(_category);
            classification.SetFlowBreak(_category, true);
            classification.Controls.Add(new Label { Text = "変更理由", AutoSize = true }); classification.Controls.Add(_reason);
            classification.Controls.Add(Button("関連付け・分類", Assign, 160));
            classification.Controls.Add(Button("この案件との関連を解除", Unassign, 230));
            classification.Controls.Add(Button("分類候補を見る", SuggestClassification, 180));
            classification.Controls.Add(Button("この資料から規則作成", CreateRule, 220));
            layout.Controls.Add(classification, 0, 2);
            foreach (var pair in new[] { new[] { "OriginalName", "元のファイル名" }, new[] { "Date", "日付・根拠" }, new[] { "Received", "受領日時" }, new[] { "Status", "関連案件" }, new[] { "Snippet", "本文一致箇所" } })
                _grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = pair[0], HeaderText = pair[1], AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            layout.Controls.Add(_grid, 0, 3);
            var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3 };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190)); footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190));
            footer.Controls.Add(_status, 0, 0);
            footer.Controls.Add(Button("原本の場所を開く", OpenOriginalLocation, 180), 1, 0);
            footer.Controls.Add(Button("案件フォルダを開く", OpenProjectDirectory, 180), 2, 0);
            layout.Controls.Add(footer, 0, 4);
            Controls.Add(layout);
            AllowDrop = true; drop.AllowDrop = true; _grid.AllowDrop = true;
            foreach (var control in new Control[] { this, drop, _grid })
            {
                control.DragEnter += (s, e) => e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
                control.DragDrop += (s, e) =>
                {
                    var paths = e.Data?.GetData(DataFormats.FileDrop) as string[];
                    if (paths != null) BeginInvoke((Action)(() => ImportDroppedFiles(paths)));
                };
            }
            _onlyUnassigned.CheckedChanged += (s, e) => DisplayRows();
            _search.TextChanged += (s, e) => { _bodyMatches = null; foreach (var row in _rows) row.Snippet = ""; DisplayRows(); };
            var projects = new List<SalesProject>(_services.Db.ListSalesProjects());
            _project.DataSource = projects;
            if (initialProject.HasValue) _project.SelectedItem = projects.FirstOrDefault(p => p.Id == initialProject.Value);
            Run(Reload);
        }

        private LocalDocumentStore Store()
        {
            if (!Directory.Exists(_services.WorkspaceRoot)) throw new DirectoryNotFoundException("設定された保存ルートが見つかりません。");
            return new LocalDocumentStore(StoreRoot);
        }
        private void Browse()
        {
            using (var dialog = new OpenFileDialog { Multiselect = true, Title = "保管するファイルを選ぶ" })
                if (dialog.ShowDialog(this) == DialogResult.OK) ImportFiles(dialog.FileNames);
        }
        internal void ImportDroppedFiles(string[] paths) => Run(() => ImportFiles(paths));

        private void ImportFiles(string[] paths)
        {
            var failures = Background.Run(this, "原本をローカルへ保全しています。", () =>
            {
                var store = Store();
                var errors = new List<string>();
                foreach (var path in paths)
                {
                    try
                    {
                        var receipt = store.Receive(path, Guid.NewGuid(), DateTimeOffset.Now);
                        try { store.ApplyAutomaticClassification(receipt.Id, _services.Db.ListSalesProjects(), DateTimeOffset.Now); }
                        catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is ArgumentException || ex is SerializationException || ex is FormatException || ex is Microsoft.Data.Sqlite.SqliteException)
                        { errors.Add(Path.GetFileName(path) + "（原本は保存済み、分類結果を確認）: " + ex.Message); }
                    }
                    catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is ArgumentException || ex is SerializationException)
                    { errors.Add(Path.GetFileName(path) + ": " + ex.Message); }
                }
                return errors;
            });
            Reload();
            if (failures.Count > 0) MessageBox.Show(this, string.Join("\r\n", failures), "取込・分類の確認事項", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        // 営業案件のフォルダ（Work space＼_営業案件＼…）に置いたファイルのうち、まだ取り込んでいないものを取り込み、この案件の資料にする。
        private void ImportFromProjectFolder()
        {
            var id = Project().Id;
            var project = _services.Db.GetSalesProject(id) ?? throw new InvalidOperationException("案件が見つかりません。"); // フォルダの場所は最新を読む
            var root = _services.WorkspaceRoot;
            var others = new List<string>();
            foreach (var p in _services.Db.ListSalesProjects().Where(p => p.Id != id && p.FolderPath.Length > 0))
            {
                try { others.Add(ProjectFolders.FullPath(root, p.FolderPath)); }
                catch (InvalidOperationException) { } // Work spaceの外を指す記録は、比べる必要がない
            }
            var plan = Background.Run(this, "案件のフォルダの中を確かめています（まだ取り込みません）。", () => ProjectFolderIntake.Plan(Store(), project, root, others));
            var skipped = plan.Items.Where(i => !i.WillImport).GroupBy(i => i.Status).Select(g => g.Key + " " + g.Count() + "件").ToList();
            var summary = "フォルダ：" + plan.FolderPath + "\r\n"
                + (skipped.Count > 0 ? "取り込まない：" + string.Join("・", skipped) + "\r\n" : "")
                + (plan.Excluded.Count > 0 ? "読まなかった：" + plan.Excluded.Count + "件（一時ファイル・隠しファイル・リンク・中の案件のフォルダなど）\r\n" : "")
                + (plan.Truncated ? "▲ ファイルが" + ProjectFolderIntake.MaxFiles + "件を超えたため、途中までしか数えていません。\r\n" : "");
            if (plan.ImportCount == 0)
            {
                MessageBox.Show(this, "取り込むファイルはありません。\r\n\r\n" + summary, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var list = plan.Items.Where(i => i.WillImport).Take(20).Select(i => "・" + i.RelativePath + "（" + i.Status + "／分類：" + i.Category + "）");
            var more = plan.ImportCount > 20 ? "\r\n…ほか" + (plan.ImportCount - 20) + "件" : "";
            if (MessageBox.Show(this, plan.ImportCount + "件を資料の保管庫へ取り込み、「" + project.Name + "」の資料にしますか？\r\n元のファイルは動かさず、変更もしません。\r\n\r\n"
                + string.Join("\r\n", list) + more + "\r\n\r\n" + summary, Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            var result = Background.Run(this, "案件のフォルダから原本を保全しています。", () => ProjectFolderIntake.Import(Store(), project, plan, DateTimeOffset.Now));
            Reload();
            _status.Text = "案件のフォルダから " + result.Imported + "件取り込んだ。分類は「関連付け・分類」で直せる。" + (result.Errors.Count > 0 ? "\r\n▲ 確認が要るもの " + result.Errors.Count + "件" : "");
            if (result.Errors.Count > 0)
                MessageBox.Show(this, string.Join("\r\n", result.Errors.Take(30)) + (result.Errors.Count > 30 ? "\r\n…ほか" + (result.Errors.Count - 30) + "件" : ""),
                    "取り込みの確認事項", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        private void Reload()
        {
            _bodyMatches = null;
            _rows.Clear();
            if (Directory.Exists(StoreRoot))
            {
                var store = Store();
                var assignments = store.ListAssignments();
                var names = _services.Db.ListSalesProjects().ToDictionary(p => p.Id.ToString("N"), p => p.Name);
                _rows = store.ListReceipts().Select(receipt =>
                {
                    var links = assignments.Where(a => a.ReceiptId == receipt.Id).ToList();
                    return new ReceiptRow(receipt, links.Select(a => (names.TryGetValue(a.ProjectId, out var name) ? name : "案件情報なし") + ":" + a.Category).ToArray(),
                        links.Select(a => a.ProjectId).ToArray());
                }).ToList();
            }
            DisplayRows();
        }
        private void DisplayRows()
        {
            var words = _search.Text.Split(new[] { ' ', '　' }, StringSplitOptions.RemoveEmptyEntries);
            _grid.DataSource = _rows.Where(r => InScope(r)
                && (_bodyMatches != null ? _bodyMatches.ContainsKey(r.Receipt.Id) : words.All(word => (r.OriginalName + " " + r.Date + " " + r.Status).IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0))).ToList();
            _status.Text = (_scope == null ? "受領 " + _rows.Count + "件" : "この案件の資料 " + _rows.Count(r => r.ProjectIds.Contains(_scope)) + "件")
                + " / 未分類 " + _rows.Count(r => r.Unassigned) + "件\r\n日付未指定は取込日を暫定使用。AI・外部通信なし。";
        }

        // 案件画面の中では、その案件の資料（または未分類）だけ。通常は従来どおり「未分類のみ」で切り替える。
        private bool InScope(ReceiptRow row)
        {
            if (_onlyUnassigned.Checked) return row.Unassigned;
            return _scope == null || row.ProjectIds.Contains(_scope);
        }

        void IProjectScopedView.LockProject() => _project.Enabled = false;

        bool IProjectScopedView.ConfirmLeave() => true;

        void IProjectScopedView.RefreshView() => Run(Reload);
        private void SearchBody()
        {
            var query = _search.Text;
            var result = Background.Run(this, "ローカルの本文を検索しています。", () => Store().SearchText(query));
            _bodyMatches = result.Hits.ToDictionary(h => h.ReceiptId, h => h.Snippet);
            foreach (var row in _rows) row.Snippet = _bodyMatches.TryGetValue(row.Receipt.Id, out var snippet) ? snippet : "";
            DisplayRows();
            _status.Text = "検索一致 " + result.Hits.Count + "件 / 本文対象外 " + result.FilenameOnly + "件 / サイズ・文字数制限 " + result.Limited + "件";
            if (result.Errors.Count > 0 || result.HitLimitReached)
                MessageBox.Show(this, (result.HitLimitReached ? "一致件数の上限に達しました。検索語を絞ってください。\r\n" : "") + string.Join("\r\n", result.Errors), Text);
        }

        private void CreateRule()
        {
            var receipt = Selected(); var project = _project.SelectedItem as SalesProject;
            var links = Store().ListAssignments().Where(a => a.ReceiptId == receipt.Id).ToList();
            var target = links.Count == 1 ? Guid.Parse(links[0].ProjectId) : project?.Id;
            var category = links.Count == 1 ? links[0].Category : _category.SelectedItem as string ?? "その他";
            using (var dialog = new ClassificationRulesForm(_services, receipt, target, category)) dialog.ShowDialog(this);
            Reload();
        }
        private void SuggestClassification()
        {
            var receipt = Selected(); var suggestion = Background.Run(this, "分類規則を照合しています。", () => Store().SuggestClassification(receipt.Id, _services.Db.ListSalesProjects()));
            if (suggestion.HasAssignmentHistory) throw new InvalidOperationException("手動分類または関連解除の履歴があります。変更する場合は関連先・分類を選び、既存の分類ボタンで確認してください。");
            if (suggestion.TooManyMatches) throw new InvalidOperationException("20件を超える規則に一致しました。規則を絞ってください。");
            if (suggestion.Candidates.Count == 0) { MessageBox.Show(this, "一致する分類規則がない。必要なら「この資料から規則作成」で条件を登録できる。", Text); return; }
            using (var dialog = new ClassificationCandidateForm(receipt, suggestion))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK || dialog.SelectedCandidate == null) return;
                var chosen = dialog.SelectedCandidate;
                Background.Run(this, "候補を再確認して関連付けています。", () =>
                { Store().ApplyClassificationSuggestion(receipt.Id, chosen.ProjectId, chosen.Category, suggestion.ReviewToken, _services.Db.ListSalesProjects(), DateTimeOffset.Now); return true; });
            }
            Reload();
        }

        private void Assign()
        {
            var receipt = Selected(); var project = Project(); var category = (string)_category.SelectedItem; var reason = _reason.Text;
            if (MessageBox.Show(this, "「" + receipt.OriginalName + "」を「" + project.Name + " / " + category + "」へ関連付けますか？", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            Background.Run(this, "関連付けと経過ログを保存しています。", () => { Store().Assign(receipt.Id, project, category, reason, DateTimeOffset.Now); return true; });
            Reload();
        }
        private void Unassign()
        {
            var receipt = Selected(); var project = Project(); var reason = _reason.Text;
            if (MessageBox.Show(this, "「" + project.Name + "」との関連だけを解除しますか？原本と履歴は残ります。", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            Background.Run(this, "関連解除を記録しています。", () => { Store().Unassign(receipt.Id, project, reason, DateTimeOffset.Now); return true; });
            Reload();
        }
        private void Recover()
        {
            var result = Background.Run(this, "中断処理と原本の整合性を確認しています。", () => Store().Recover());
            MessageBox.Show(this, "復旧した受領記録: " + result.RecoveredReceipts + "件\r\n"
                + (result.Issues.Count == 0 ? "問題は検出されなかった。" : string.Join("\r\n", result.Issues)), Text,
                MessageBoxButtons.OK, result.Issues.Count == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            Reload();
        }
        private void OpenOriginalLocation()
        {
            var receipt = Selected();
            var path = Background.Run(this, "原本を確認しています。", () => Store().OriginalPath(receipt.Id));
            Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
        }
        private void OpenProjectDirectory()
        { var project = Project(); Process.Start(new ProcessStartInfo(Store().EnsureProjectDirectory(project)) { UseShellExecute = true }); }
        private DocumentReceipt Selected() => (_grid.CurrentRow?.DataBoundItem as ReceiptRow)?.Receipt ?? throw new InvalidOperationException("受領記録を選んでください。");
        private SalesProject Project() => _project.SelectedItem as SalesProject ?? throw new InvalidOperationException("関連先の営業案件を選んでください。");
        private Button Button(string text, Action action, int width)
        { var button = UiStyle.CreateButton(text, false, width); button.Click += (s, e) => Run(action); return button; }
        private void Run(Action action)
        {
            try { action(); }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is ArgumentException || ex is SerializationException || ex is FormatException || ex is System.ComponentModel.Win32Exception)
            { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
        private sealed class ReceiptRow
        {
            public DocumentReceipt Receipt { get; }
            public string OriginalName => Receipt.OriginalName;
            public string Snippet { get; set; } = "";
            public string Date => Receipt.DateDisplay;
            public string Received => Receipt.ReceivedAt;
            public bool Unassigned { get; }
            public string Status { get; }
            public string[] ProjectIds { get; }
            public ReceiptRow(DocumentReceipt receipt, string[] links, string[] projectIds)
            { Receipt = receipt; Unassigned = links.Length == 0; Status = Unassigned ? "未分類" : string.Join(" / ", links); ProjectIds = projectIds; }
        }
    }
}
