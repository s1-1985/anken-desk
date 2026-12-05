using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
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
        public WorkspaceBackupForm(AppServices services)
        {
            _services = services; UiStyle.Apply(this); Text = "データ一式の控え・復元"; ClientSize = new Size(1000, 650);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 4, ColumnCount = 1, Padding = new Padding(16) };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 150)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
            layout.Controls.Add(new Label { Dock = DockStyle.Fill, Text = "DB・設定、保存ルート内の全資料、メールの保存途中データをまとめて控える。\r\n会社で許可された保存先を選んでください。暗号化はしない。Outlook本体・アプリ本体・保存ルート外の資料は含まない。\r\n実行中はExplorer・他アプリからも対象ファイルを編集しないでください。\r\n復元は新しいフォルダへ展開する。現在のDBや資料を上書きせず、復元版を別起動して確認できる。\r\n現在のデータ: " + AppServices.DataDir() + "\r\n保存ルート: " + services.WorkspaceRoot }, 0, 0);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true };
            actions.Controls.Add(Button("データ一式の控えを作る", Create, 240));
            actions.Controls.Add(Button("控えの整合性を確認", Verify, 230));
            actions.Controls.Add(Button("新しいフォルダへ復元", Restore, 240));
            layout.Controls.Add(actions, 0, 1); layout.Controls.Add(_status, 0, 2);
            var footer = new FlowLayoutPanel { Dock = DockStyle.Fill };
            footer.Controls.Add(Button("復元版を別起動して確認", Launch, 260));
            layout.Controls.Add(footer, 0, 3); Controls.Add(layout);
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
            var path = Background.Run(this, "データ一式をコピー・検証しています。完了までファイルを編集しないでください。", () =>
                WorkspaceBackup.Create(_services.Db.Path, workspace, Path.Combine(AppServices.DataDir(), "mail-staging"), destination, DateTimeOffset.Now));
            _status.Text = "控えを作成・検証した。\r\n" + path + "\r\nこのフォルダ全体を保管する。backup.jsonだけでは復元できない。";
        }
        private void Verify()
        {
            var package = Pick("backup.jsonが入っている控えフォルダを選んでください"); if (package == null) return;
            var manifest = Background.Run(this, "全ファイルのハッシュとDBを検査しています。", () => WorkspaceBackup.Verify(package));
            _status.Text = "整合性検査に成功した。\r\n" + package + "\r\n作成日時: " + manifest.CreatedAt + "\r\nファイル数: " + manifest.Files.Count
                + "\r\nこれは内容の正しさや作成者を保証する検査ではない。";
        }
        private void Restore()
        {
            var package = Pick("復元する控えフォルダを選んでください"); if (package == null) return;
            var parent = Pick("新しい復元フォルダを作る場所を選んでください"); if (parent == null) return;
            var name = "anken-restored-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6);
            if (MessageBox.Show(this, "現在のデータを残し、次の新しいフォルダへ復元します。\r\n" + Path.Combine(parent, name), Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            var result = Background.Run(this, "控えを検証し、新しいフォルダへ復元しています。", () => WorkspaceBackup.Restore(package, parent, name));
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
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is FormatException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is ArgumentException
                    || ex is SerializationException || ex is Microsoft.Data.Sqlite.SqliteException || ex is System.ComponentModel.Win32Exception)
                { _status.Text = "処理を完了できなかった。\r\n" + ex.Message; }
            };
            return button;
        }
    }
}
