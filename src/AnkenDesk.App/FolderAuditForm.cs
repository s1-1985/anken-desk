using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>
    /// フォルダの点検（DECISIONS 18、FOLDER_AUDIT.md）。Explorerで直接動かした・足した・消したファイルを、前回の点検と比べて出す。
    /// 品番フォルダの直下に置かれたファイルには行き先の候補を出す。移すのは本人が選んで確認したときだけ。
    /// </summary>
    internal sealed class FolderAuditForm : Form
    {
        private const string NoTarget = "（選ぶ）";
        private readonly AppServices _services;
        private readonly Label _summary = new Label { Dock = DockStyle.Fill, AutoEllipsis = true };
        private readonly DataGridView _changes = Grid();
        private readonly DataGridView _misplaced = Grid();
        // 最後に選んだ一覧。ボタンを押すとフォーカスがボタンへ移るため、フォーカスでは判定できない
        private DataGridView? _lastGrid;
        private readonly Button _accept;
        private FolderAuditResult? _result;
        private string _workspace = "";
        private Dictionary<long, AnkenRecord> _ankens = new Dictionary<long, AnkenRecord>();

        private static string SnapshotPath => Path.Combine(AppServices.DataDir(), "folder-audit.json");

        public FolderAuditForm(AppServices services)
        {
            _services = services;
            UiStyle.Apply(this);
            Text = "Explorerでの変更の点検";
            ClientSize = new Size(1180, 760);

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(12) };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));   // 説明
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // 操作
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));   // 見出し：変化
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));   // 見出し：置き場所
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
            root.Controls.Add(new Label
            {
                Dock = DockStyle.Fill, AutoEllipsis = true,
                Text = "登録済みの品番フォルダを読み、前回の点検から増えた・なくなった・名前や場所が変わったファイルを出す（読むだけ）。\r\n"
                    + "品番フォルダの直下に置かれたファイルは、行き先を選んで移せる。移す前に確認し、上書きはしない。",
            }, 0, 0);

            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0) };
            actions.Controls.Add(Button("点検する", Check, 140, true));
            _accept = Button("確認した（今の状態を次の基準にする）", Accept, 330, false);
            _accept.Enabled = false;
            actions.Controls.Add(_accept);
            actions.Controls.Add(_summary);
            _summary.AutoSize = true; _summary.Dock = DockStyle.None; _summary.Margin = new Padding(12, 14, 3, 3);
            root.Controls.Add(actions, 0, 1);

            root.Controls.Add(Heading("前回の点検からの変化"), 0, 2);
            foreach (var c in new[] { new[] { "Kind", "変化", "170" }, new[] { "Quote", "品番", "220" }, new[] { "OldPath", "前の場所（品番フォルダの中）", "0" },
                new[] { "NewPath", "今の場所（品番フォルダの中）", "0" }, new[] { "Written", "更新日時", "130" } })
                AddColumn(_changes, c[0], c[1], int.Parse(c[2]));
            root.Controls.Add(_changes, 0, 3);

            var misplacedHead = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = new Padding(0) };
            misplacedHead.Controls.Add(Heading("品番フォルダの直下にあるファイル（15個のフォルダの外）"));
            root.Controls.Add(misplacedHead, 0, 4);
            var lower = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0) };
            lower.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            lower.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 280));
            _misplaced.ReadOnly = false;
            AddColumn(_misplaced, "Quote", "品番", 220, true);
            AddColumn(_misplaced, "FileName", "ファイル名", 0, true);
            var target = new DataGridViewComboBoxColumn
            {
                DataPropertyName = "Target", HeaderText = "移す先", Width = 230, FlatStyle = FlatStyle.Flat,
                DisplayStyle = DataGridViewComboBoxDisplayStyle.DropDownButton,
            };
            target.Items.Add(NoTarget);
            target.Items.AddRange(FolderNames.Subfolders.Cast<object>().ToArray());
            _misplaced.Columns.Add(target);
            AddColumn(_misplaced, "Reason", "候補の理由", 190, true);
            _misplaced.CurrentCellDirtyStateChanged += (s, e) => { if (_misplaced.IsCurrentCellDirty) _misplaced.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            _misplaced.DataError += (s, e) => e.ThrowException = false;
            _changes.Enter += (s, e) => _lastGrid = _changes;
            _misplaced.Enter += (s, e) => _lastGrid = _misplaced;
            lower.Controls.Add(_misplaced, 0, 0);
            var side = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            side.Controls.Add(Button("行き先を選んだファイルを移す…", MoveSelected, 266, true));
            side.Controls.Add(Button("選んだファイルの場所を開く", OpenLocation, 266, false));
            side.Controls.Add(new Label
            {
                AutoSize = true, MaximumSize = new Size(266, 0), Margin = new Padding(3, 8, 3, 3),
                Text = "候補は名前の語（議事録・手配書・測定・図面など）から推したもの。合わなければ選び直す。",
            });
            lower.Controls.Add(side, 1, 0);
            root.Controls.Add(lower, 0, 5);
            Controls.Add(root);

            _summary.Text = "まだ点検していない。";
        }

        private static DataGridView Grid() => new DataGridView
        {
            Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = true, AutoGenerateColumns = false, BackgroundColor = Color.White,
        };

        private static void AddColumn(DataGridView grid, string property, string header, int width, bool readOnly = true)
        {
            grid.Columns.Add(width == 0
                ? new DataGridViewTextBoxColumn { DataPropertyName = property, HeaderText = header, ReadOnly = readOnly, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, MinimumWidth = 140 }
                : new DataGridViewTextBoxColumn { DataPropertyName = property, HeaderText = header, ReadOnly = readOnly, Width = width });
        }

        private static Label Heading(string text) => new Label
        {
            Text = text, AutoSize = true, Margin = new Padding(3, 8, 3, 3), Font = new Font(SystemFonts.DefaultFont.FontFamily, 10F, FontStyle.Bold),
        };

        private void Check()
        {
            var workspace = _services.WorkspaceRoot;
            var ankens = _services.Db.ListAnkens();
            var previous = FolderAudit.Load(SnapshotPath);
            var result = Background.Run(this, "品番フォルダを読んでいます。", () => FolderAudit.Scan(workspace, ankens, previous, DateTimeOffset.Now));
            _workspace = workspace;
            _ankens = ankens.ToDictionary(a => a.Id);
            _result = result;
            if (!result.HadBaseline)
                FolderAudit.Save(SnapshotPath, result.Current); // 初回（または保存ルートを変えたあと）は、今の状態を基準にする
            _changes.DataSource = result.Changes.Select(c => new ChangeRow(c, QuoteName(c.AnkenId), FolderOf(c.AnkenId))).ToList();
            _misplaced.DataSource = new System.ComponentModel.BindingList<MisplacedRow>(
                result.Misplaced.Select(m => new MisplacedRow(m, QuoteName(m.AnkenId))).ToList());
            _accept.Enabled = result.HadBaseline && result.Changes.Count > 0;
            var parts = new List<string>
            {
                "ファイル " + result.Current.Files.Count + "個",
                result.HadBaseline ? "変化 " + result.Changes.Count + "件（前回 " + When(result.BaselineTakenAt) + "）" : "初回の点検。今の状態を基準として記録した",
                "直下のファイル " + result.Misplaced.Count + "件",
            };
            if (result.MissingFolderAnkenIds.Count > 0) parts.Add("▲ フォルダが見つからない品番 " + result.MissingFolderAnkenIds.Count + "件（「登録済みの案件のフォルダを確認」で直す）");
            if (result.SkippedLinks.Count > 0) parts.Add("リンク・読めない場所 " + result.SkippedLinks.Count + "件は見ていない");
            _summary.Text = string.Join(" ／ ", parts);
        }

        private void Accept()
        {
            var result = _result ?? throw new InvalidOperationException("先に点検してください。");
            if (MessageBox.Show(this, "今のファイルの状態を、次の点検の基準にします。\r\n表示している " + result.Changes.Count + "件の変化は、次の点検では出なくなります。よろしいですか。",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            FolderAudit.Save(SnapshotPath, result.Current);
            _accept.Enabled = false;
            _summary.Text = "今の状態を基準にした（" + When(result.Current.TakenAt) + "）。";
        }

        private void MoveSelected()
        {
            var result = _result ?? throw new InvalidOperationException("先に点検してください。");
            if (!string.Equals(_workspace, _services.WorkspaceRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("保存ルートが変わりました。点検し直してください。");
            _misplaced.EndEdit();
            var rows = ((IEnumerable<MisplacedRow>)_misplaced.DataSource ?? Enumerable.Empty<MisplacedRow>())
                .Where(r => r.Target != NoTarget && r.Target.Length > 0).ToList();
            if (rows.Count == 0) throw new InvalidOperationException("「移す先」を選んだファイルがありません。");
            var lines = rows.Take(15).Select(r => "・" + r.Quote + "：" + r.FileName + " → " + r.Target);
            var more = rows.Count > 15 ? "\r\n…ほか " + (rows.Count - 15) + "件" : "";
            if (MessageBox.Show(this, rows.Count + "件のファイルを、品番フォルダの中のフォルダへ移します。同じ名前があれば「 (2)」などを付け、上書きはしません。\r\n\r\n"
                + string.Join("\r\n", lines) + more + "\r\n\r\nよろしいですか。",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            var baseline = FolderAudit.Load(SnapshotPath);
            var moved = 0; var errors = new List<string>();
            foreach (var row in rows)
            {
                try
                {
                    if (!_ankens.TryGetValue(row.File.AnkenId, out var anken)) throw new InvalidOperationException("品番の記録が見つかりません。");
                    var destination = FolderAudit.MoveMisplaced(_workspace, anken, row.File, row.Target);
                    if (baseline != null) FolderAudit.ReplacePath(baseline, _workspace, row.File.FullPath, destination);
                    moved++;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is ArgumentException)
                {
                    errors.Add(row.FileName + "：" + ex.Message);
                }
            }
            if (baseline != null && moved > 0) FolderAudit.Save(SnapshotPath, baseline);
            Check();
            var message = moved + "件を移した。";
            if (errors.Count > 0) message += "\r\n▲ 移せなかったもの " + errors.Count + "件：\r\n" + string.Join("\r\n", errors.Take(10));
            MessageBox.Show(this, message, Text, MessageBoxButtons.OK, errors.Count > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        }

        private void OpenLocation()
        {
            string? path = null;
            if (_lastGrid == _misplaced && _misplaced.CurrentRow?.DataBoundItem is MisplacedRow m) path = m.File.FullPath;
            else if (_lastGrid != _misplaced && _changes.CurrentRow?.DataBoundItem is ChangeRow c && c.Change.NewPath.Length > 0) path = Path.Combine(_workspace, c.Change.NewPath);
            else if (_lastGrid != _changes && _misplaced.CurrentRow?.DataBoundItem is MisplacedRow m2) path = m2.File.FullPath;
            if (path == null) throw new InvalidOperationException("今あるファイルの行を選んでください。");
            if (!File.Exists(path)) throw new InvalidOperationException("ファイルが見つかりません。点検し直してください。");
            Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
        }

        // 品番フォルダの中の場所は、品番の列と重ならないよう品番フォルダからの相対で出す。
        private string FolderOf(long id) => _ankens.TryGetValue(id, out var a) ? a.FolderPath : "";

        private string QuoteName(long id) =>
            _ankens.TryGetValue(id, out var a) ? a.ClientName + " / " + a.PartNumber : "（削除された品番 " + id + "）";

        private static string When(string iso) =>
            DateTimeOffset.TryParse(iso, out var at) ? at.ToLocalTime().ToString("yyyy/MM/dd HH:mm") : iso;

        private Button Button(string text, Action action, int width, bool primary)
        {
            var button = UiStyle.CreateButton(text, primary, width);
            button.Click += (s, e) =>
            {
                try { action(); }
                catch (Exception ex) when (ex is InvalidOperationException || ex is IOException || ex is UnauthorizedAccessException
                    || ex is ArgumentException || ex is System.ComponentModel.Win32Exception)
                { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            };
            return button;
        }

        private sealed class ChangeRow
        {
            private readonly string _folder;
            public ChangeRow(FolderChange change, string quote, string folder) { Change = change; Quote = quote; _folder = folder; }
            public FolderChange Change { get; }
            public string Kind => Change.KindLabel;
            public string Quote { get; }
            public string OldPath => Short(Change.OldPath);
            public string NewPath => Short(Change.NewPath);
            private string Short(string path) =>
                _folder.Length > 0 && path.StartsWith(_folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    ? path.Substring(_folder.Length + 1) : path;
            public string Written => Change.Kind == FolderChangeKind.Removed ? "" : Change.LastWriteUtc.ToLocalTime().ToString("yyyy/MM/dd HH:mm");
        }

        private sealed class MisplacedRow
        {
            public MisplacedRow(MisplacedFile file, string quote)
            {
                File = file; Quote = quote; Target = file.SuggestedFolder.Length > 0 ? file.SuggestedFolder : NoTarget;
            }
            public MisplacedFile File { get; }
            public string Quote { get; }
            public string FileName => File.FileName;
            public string Target { get; set; }
            public string Reason => File.SuggestionReason.Length > 0 ? File.SuggestionReason : "候補なし";
        }
    }
}
