using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    internal sealed class WorkspaceBackupForm : Form
    {
        private readonly AppServices _services;
        private readonly TextBox _status = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
        private string? _restoredDataDirectory;
        // 催促と自動の控え（BACKUP_REMINDER.md）
        private readonly Label _last = new Label { Left = 0, Top = 0, Width = 940, Height = 24 };
        private readonly ComboBox _interval = new ComboBox { Left = 150, Top = 30, Width = 150, DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly CheckBox _auto = new CheckBox { Left = 320, Top = 30, Width = 620, Height = 28,
            Text = "起動時、間隔が過ぎていれば下の保存先へ自動で控えを作る（古い控えは消さない）" };
        private readonly TextBox _destination = new TextBox { Left = 0, Top = 68, Width = 560, ReadOnly = true };
        public WorkspaceBackupForm(AppServices services)
        {
            _services = services; UiStyle.Apply(this); Text = "データ一式の控え・復元"; ClientSize = new Size(1000, 650);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 5, ColumnCount = 1, Padding = new Padding(16) };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 150)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 130));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
            layout.Controls.Add(new Label { Dock = DockStyle.Fill, Text = "DB・設定、保存ルート内の全資料、メールの保存途中データをまとめて控える。\r\n会社で許可された保存先を選んでください。暗号化はしない。Outlook本体・アプリ本体・保存ルート外の資料は含まない。\r\n実行中はExplorer・他アプリからも対象ファイルを編集しないでください。\r\n復元は新しいフォルダへ展開する。現在のDBや資料を上書きせず、復元版を別起動して確認できる。\r\n現在のデータ: " + AppServices.DataDir() + "\r\n保存ルート: " + services.WorkspaceRoot }, 0, 0);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true };
            actions.Controls.Add(Button("データ一式の控えを作る", Create, 240));
            actions.Controls.Add(Button("控えの整合性を確認", Verify, 230));
            actions.Controls.Add(Button("新しいフォルダへ復元", Restore, 240));
            layout.Controls.Add(actions, 0, 1); layout.Controls.Add(BuildSchedule(), 0, 2); layout.Controls.Add(_status, 0, 3);
            var footer = new FlowLayoutPanel { Dock = DockStyle.Fill };
            footer.Controls.Add(Button("復元版を別起動して確認", Launch, 260));
            layout.Controls.Add(footer, 0, 4); Controls.Add(layout);
        }
        private Control BuildSchedule()
        {
            var panel = new Panel { Dock = DockStyle.Fill };
            foreach (var days in BackupReminder.IntervalChoices) _interval.Items.Add(BackupReminder.IntervalLabel(days));
            _interval.SelectedIndex = BackupReminder.IntervalChoices.ToList().IndexOf(_services.BackupIntervalDays);
            _auto.Checked = _services.AutoBackup;
            _destination.Text = _services.AutoBackupDestination;
            var choose = UiStyle.CreateButton("保存先を選ぶ...", false, 160);
            choose.Left = 570; choose.Top = 62;
            choose.Click += (s, e) =>
            {
                var picked = Pick("自動の控えの保存先を選んでください（会社で許可された、保存ルートやアプリのデータ領域と別の場所）");
                if (picked != null) _destination.Text = picked;
            };
            var save = UiStyle.CreateButton("この設定を保存", true, 180);
            save.Left = 740; save.Top = 62;
            save.Click += (s, e) => SaveSchedule();
            panel.Controls.AddRange(new Control[]
            {
                _last, new Label { Text = "控えの催促", Left = 0, Top = 34, Width = 150, Height = 24 }, _interval, _auto, _destination, choose, save,
            });
            RefreshLast();
            return panel;
        }
        private void RefreshLast()
        {
            DateTimeOffset? last = null;
            try { last = BackupReminder.LastAt(_services.Db); } catch (Microsoft.Data.Sqlite.SqliteException) { }
            _last.Text = BackupReminder.DescribeLast(last) + "　期限が来たらホームで知らせる。";
        }
        private void SaveSchedule()
        {
            var destination = _destination.Text.Trim();
            var days = BackupReminder.IntervalChoices[Math.Max(0, _interval.SelectedIndex)];
            if (_auto.Checked && days == 0) { _status.Text = "自動の控えを作るには、催促の間隔（日数）を選んでください。"; return; }
            if (_auto.Checked && destination.Length == 0) { _status.Text = "自動の控えを作るには、保存先を選んでください。"; return; }
            if (_auto.Checked && !Directory.Exists(destination)) { _status.Text = "保存先が見つからない。\r\n" + destination; return; }
            _services.BackupIntervalDays = days;
            _services.AutoBackup = _auto.Checked;
            _services.AutoBackupDestination = destination;
            _status.Text = "設定を保存した。催促：" + BackupReminder.IntervalLabel(days) + "、自動の控え：" + (_auto.Checked ? "作る（" + destination + "）" : "作らない");
        }
        private string? Pick(string description)
        {
            using (var dialog = new FolderBrowserDialog { Description = description })
                return dialog.ShowDialog(this) == DialogResult.OK ? dialog.SelectedPath : null;
        }
        private void Create()
        {
            var destination = Pick("会社で許可された、保存ルートやアプリのデータ領域と別のバックアップ先を選んでください"); if (destination == null) return;
            if (MessageBox.Show(this, "次の場所へデータ一式をコピーします。\r\n" + destination + "\r\n\r\n外部でのファイル編集を止めてから実行してください。", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            var workspace = _services.WorkspaceRoot;
            // メール追跡が資料を書き込んでいる間に控えると、途中で変更を検出して失敗するため、同時に動かさない
            if (!MailSyncGate.TryEnter()) { _status.Text = "メール追跡が動いているため、控えを作らなかった。少し待ってからもう一度押してください。"; return; }
            string path;
            try
            {
                path = Background.RunCancelable(this, "控えの作成を準備しています。", (cancellation, progress) =>
                    WorkspaceBackup.Create(_services.Db.Path, workspace, Path.Combine(AppServices.DataDir(), "mail-staging"),
                        destination, DateTimeOffset.Now, cancellation, progress));
            }
            finally { MailSyncGate.Exit(); }
            BackupReminder.RecordSuccess(_services.Db, DateTimeOffset.Now);
            RefreshLast();
            _status.Text = "控えを作成・検証した。\r\n" + path + "\r\nこのフォルダ全体を保管する。backup.jsonだけでは復元できない。";
        }
        private void Verify()
        {
            var package = Pick("backup.jsonが入っている控えフォルダを選んでください"); if (package == null) return;
            var manifest = Background.RunCancelable(this, "整合性検査を準備しています。", (cancellation, progress) =>
                WorkspaceBackup.Verify(package, cancellation, progress));
            _status.Text = "整合性検査に成功した。\r\n" + package + "\r\n作成日時: " + manifest.CreatedAt + "\r\nファイル数: " + manifest.Files.Count
                + "\r\nこれは内容の正しさや作成者を保証する検査ではない。";
        }
        private void Restore()
        {
            var package = Pick("復元する控えフォルダを選んでください"); if (package == null) return;
            var parent = Pick("新しい復元フォルダを作る場所を選んでください"); if (parent == null) return;
            var name = "anken-restored-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6);
            var tooDeep = WorkspacePathLimit.Check(Path.Combine(parent, name, "workspace"));
            if (tooDeep != null)
            {
                MessageBox.Show(this, "この場所には復元できません。復元したデータの保存先は「" + Path.Combine(parent, name, "workspace") + "」になります。\r\n\r\n" + tooDeep,
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (MessageBox.Show(this, "現在のデータを残し、次の新しいフォルダへ復元します。\r\n" + Path.Combine(parent, name), Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            var result = Background.RunCancelable(this, "復元を準備しています。", (cancellation, progress) =>
                WorkspaceBackup.Restore(package, parent, name, cancellation, progress));
            _restoredDataDirectory = result.DataDirectory;
            _status.Text = "別フォルダへの復元が完了した。現在のデータは使用を継続している。\r\n" + result.Root
                + "\r\n「復元版を別起動して確認」で、復元したコピーを使用できる。次回以降も同じ起動引数を使う。\r\n"
                + "\"" + Application.ExecutablePath + "\" --data-dir \"" + result.DataDirectory + "\"";
        }
        private void Launch()
        {
            if (_restoredDataDirectory == null) throw new InvalidOperationException("先に新しいフォルダへ復元してください。");
            DataDirectoryArguments.Resolve(new[] { "--data-dir", _restoredDataDirectory }, AppServices.DataDir());
            if (MessageBox.Show(this, "復元したコピーを別起動します。以後の編集は現在のデータと別々に保存されます。\r\n" + _restoredDataDirectory, Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--data-dir \"" + _restoredDataDirectory + "\"") { UseShellExecute = false });
        }
        private Button Button(string text, Action action, int width)
        {
            var button = UiStyle.CreateButton(text, false, width);
            button.Click += (s, e) =>
            {
                try { action(); }
                catch (OperationCanceledException) { _status.Text = "処理を中止した。"; }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is FormatException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is ArgumentException
                    || ex is SerializationException || ex is Microsoft.Data.Sqlite.SqliteException || ex is System.ComponentModel.Win32Exception)
                { _status.Text = "処理を完了できなかった。\r\n" + ex.Message; }
            };
            return button;
        }
    }
}
