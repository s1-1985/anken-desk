using System;
using System.Linq;
using System.Drawing;
using AnkenDesk.Core;
using System.IO;
using System.Windows.Forms;

namespace AnkenDesk.App
{
    /// <summary>案件フォルダを作る場所（Work space）を変える。</summary>
    internal sealed class SettingsForm : Form
    {
        private readonly AppServices _services;
        private readonly TextBox _path;
        private readonly TextBox _cc;
        private readonly CheckBox _category;
        private readonly CheckBox _trackOnStartup;
        private readonly CheckBox _trackPeriodically;
        private readonly ComboBox _trackInterval;
        private readonly CheckBox _closeToTray;
        private readonly CheckBox _autoStart;
        private readonly bool _autoStartWas;
        private readonly TextBox _company;
        private readonly TextBox _person;
        private readonly TextBox _contact;

        public SettingsForm(AppServices services)
        {
            _services = services;
            UiStyle.Apply(this);
            Text = "設定・DBの控え";
            ClientSize = new Size(720, 768);

            var help = new Label
            {
                Text = "案件を登録すると、ここに「得意先・種別のフォルダ」と「案件フォルダ」が作られます。\r\n"
                    + "初期値は、検証用のフォルダです。本物のWork spaceに変えるときは、確認が出ます。\r\n"
                    + "場所を変えても、すでにあるフォルダは移動しません。",
                Left = 16, Top = 16, Width = 688, Height = 80,
            };

            _path = new TextBox { Left = 16, Top = 110, Width = 580, Text = services.WorkspaceRoot };
            var browse = UiStyle.CreateButton("参照...", false, 100);
            browse.Left = 604; browse.Top = 104;
            browse.Click += (s, e) => Browse();

            var reset = UiStyle.CreateButton("検証用のフォルダに戻す", false, 240);
            reset.Left = 16; reset.Top = 160;
            reset.Click += (s, e) => _path.Text = AppServices.DefaultWorkspaceRoot();

            var save = UiStyle.CreateButton("保存", true, 140);
            save.Left = 424; save.Top = 356;
            save.Click += (s, e) => Save();

            var cancel = UiStyle.CreateButton("キャンセル", false, 140);
            cancel.Left = 570; cancel.Top = 356;
            cancel.Click += (s, e) => DialogResult = DialogResult.Cancel;

            var backupHelp = new Label
            {
                Text = "DBの控え: 日次は最新14個。DBの版を更新する直前の控えは別に残します。\r\n控えから戻す前の状態も保存します。移行前の控えは自動削除しません。",
                Left = 16, Top = 224, Width = 688, Height = 54,
            };
            var restore = UiStyle.CreateButton("DBの控えから戻す...", false, 260);
            restore.Left = 16; restore.Top = 284;
            restore.Click += (s, e) => RestoreFromBackup();
            var openBackup = UiStyle.CreateButton("控えのフォルダを開く", false, 240);
            openBackup.Left = 286; openBackup.Top = 284;
            var homeBands = UiStyle.CreateButton("ホームの表示…", false, 168);
            homeBands.Left = 536; homeBands.Top = 284;
            homeBands.Click += (s, e) => { using (var form = new HomeBandsForm(_services)) form.ShowDialog(this); };
            openBackup.Click += (s, e) =>
            {
                var dir = Path.Combine(AppServices.DataDir(), "backup");
                Directory.CreateDirectory(dir);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true });
            };

            // Outlook・見積書の設定
            var y = 340;
            _cc = new TextBox { Left = 16, Top = y + 28, Width = 688, Text = services.DefaultCc };
            _category = new CheckBox
            {
                Left = 16, Top = y + 70, Width = 688, Height = 30, Checked = services.MarkCategory,
                Text = "取り込んだメールに、Outlookのカテゴリ「" + InboundImporter.CategoryName + "」を付ける",
            };
            _trackOnStartup = new CheckBox
            {
                Left = 16, Top = y + 102, Width = 688, Height = 30, Checked = services.TrackMailOnStartup,
                Text = "起動時に、登録した会話のメールを追跡する（起動中のOutlookだけ使う）",
            };
            _trackPeriodically = new CheckBox
            {
                Left = 16, Top = y + 136, Width = 520, Height = 30, Checked = services.TrackMailPeriodically,
                Text = "アプリを開いている間、定期的に追跡する（起動中のOutlookだけ使う）",
            };
            _trackInterval = new ComboBox { Left = 544, Top = y + 138, Width = 160, DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (var minutes in MailPeriodicTracking.IntervalChoices) _trackInterval.Items.Add(minutes + "分ごと");
            _trackInterval.SelectedIndex = MailPeriodicTracking.IntervalChoices.ToList().IndexOf(services.TrackMailIntervalMinutes);
            _trackInterval.Enabled = _trackPeriodically.Checked;
            _trackPeriodically.CheckedChanged += (s, e) => _trackInterval.Enabled = _trackPeriodically.Checked;
            _closeToTray = new CheckBox
            {
                Left = 16, Top = y + 170, Width = 688, Height = 30, Checked = services.CloseToTray,
                Text = "閉じるボタンで終了せず、タスクトレイにしまう（トレイのアイコンの「終了」で終わる）",
            };
            _autoStartWas = AutoStartRegistry.IsEnabled();
            _autoStart = new CheckBox
            {
                Left = 16, Top = y + 204, Width = 688, Height = 30, Checked = _autoStartWas,
                Text = "Windowsにサインインしたとき自動で起動する（上をONならトレイに、OFFなら最小化で開く）",
            };
            y += 136;
            _company = new TextBox { Left = 16, Top = y + 134, Width = 340, Text = services.CompanyName };
            _person = new TextBox { Left = 364, Top = y + 134, Width = 340, Text = services.PersonName };
            _contact = new TextBox { Left = 16, Top = y + 196, Width = 688, Text = services.Contact };
            Controls.AddRange(new Control[]
            {
                new Label { Text = "見積依頼メールのCC（既定。空なら付けません。複数は「;」で区切る）", Left = 16, Top = 340, Width = 688, Height = 24 }, // 行を足すたびにずれていたので固定（CCの欄の真上）
                _cc, _category, _trackOnStartup, _trackPeriodically, _trackInterval, _closeToTray, _autoStart,
                new Label { Text = "客先見積書に載せる自社名", Left = 16, Top = y + 108, Width = 340, Height = 24 },
                new Label { Text = "担当者名", Left = 364, Top = y + 108, Width = 340, Height = 24 },
                _company, _person,
                new Label { Text = "連絡先（電話・メールなど）", Left = 16, Top = y + 170, Width = 688, Height = 24 },
                _contact,
            });
            save.Top = 708; cancel.Top = 708;

            Controls.AddRange(new Control[] { help, _path, browse, reset, backupHelp, restore, openBackup, homeBands, save, cancel });
        }

        // 控えを選んで、復元を予約する。入れ替えは、次にアプリを開いたとき（DBを開く前）に行う。
        private void RestoreFromBackup()
        {
            var backups = DbBackup.List(Path.Combine(AppServices.DataDir(), "backup"))
                .Concat(MigrationBackup.List(_services.Db.Path)).OrderByDescending(b => b.At).ToList();
            if (backups.Count == 0)
            {
                MessageBox.Show(this, "DBの控えがまだありません。", "DBの控えから戻す", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var lines = backups.Select(b => b.At.ToString("yyyy/MM/dd HH:mm", System.Globalization.CultureInfo.InvariantCulture)
                + (Path.GetFileName(b.Path).StartsWith("before-v", StringComparison.Ordinal) ? "　移行前の控え　" : "　日次の控え　")
                + "（" + (b.Size / 1024) + " KB）").ToList();
            using (var dlg = new PickListForm("DBの控えから戻す", "戻す控えを選んでください。\r\nそれ以降に入力した内容は、戻したあとは無くなります（戻す前のDBも、控えのフォルダに残します）。", lines, "この控えに戻す"))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                var chosen = backups[dlg.SelectedIndexResult];
                var ok = MessageBox.Show(this,
                    chosen.At.ToString("yyyy/MM/dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) + " の控えに戻します。\r\n\r\nアプリを再起動して入れ替えます。よろしいですか？",
                    "DBの控えから戻す", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (ok != DialogResult.Yes)
                {
                    return;
                }

                try
                {
                    DbBackup.RequestRestore(chosen.Path, _services.Db.Path);
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
                {
                    MessageBox.Show(this, "戻せませんでした。\r\n\r\n" + ex.Message, "DBの控えから戻す", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }

            _services.Db.Dispose(); // DBのファイルを掴んだままにしない（入れ替えのため）
            Program.ReleaseSingleInstance(); // 新しいプロセスが二重起動と判断しないように（TRAY_RESIDENT.md）
            Application.Restart(); // 起動時に、予約された控えと入れ替わる
            Environment.Exit(0);
        }

        private void Browse()
        {
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = "案件フォルダを作る場所を選んでください";
                if (Directory.Exists(_path.Text))
                {
                    dlg.SelectedPath = _path.Text;
                }

                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _path.Text = dlg.SelectedPath;
                }
            }
        }

        private void Save()
        {
            var path = _path.Text.Trim();
            var isDefault = string.Equals(path, AppServices.DefaultWorkspaceRoot(), System.StringComparison.OrdinalIgnoreCase);

            string? tooDeep;
            try { tooDeep = WorkspacePathLimit.Check(path); }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException || ex is System.Security.SecurityException)
            { tooDeep = "保存先のパスが正しくありません。\r\n" + ex.Message; }
            // 新しく選んだ保存先が深すぎるときは保存しない。今の保存先のままなら、ほかの設定は保存できるようにする（中身は移らないため）。
            var unchanged = string.Equals(path, _services.WorkspaceRoot, System.StringComparison.OrdinalIgnoreCase);
            if (tooDeep != null && !unchanged)
            {
                MessageBox.Show(this, tooDeep + "\r\n\r\n" + path, "設定", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (isDefault)
            {
                Directory.CreateDirectory(path);
            }
            else if (!Directory.Exists(path))
            {
                MessageBox.Show(this, "そのフォルダが見つかりません。\r\n" + path, "設定", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!isDefault)
            {
                var ok = MessageBox.Show(this,
                    "検証用ではないフォルダに、案件フォルダを作る設定になります。\r\n\r\n" + path + "\r\n\r\nよろしいですか？",
                    "設定の確認", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
                if (ok != DialogResult.Yes)
                {
                    return;
                }
            }

            if (_cc.Text.Trim().Length > 0 && !MailSender.IsValidAddressList(_cc.Text))
            {
                MessageBox.Show(this, "CCのメールアドレスが不正です（複数のときは「;」で区切ります）。", "設定", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (_autoStart.Checked != _autoStartWas)
            {
                try
                {
                    AutoStartRegistry.Set(_autoStart.Checked);
                }
                catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException || ex is InvalidOperationException || ex is ArgumentException)
                {
                    MessageBox.Show(this, "Windowsのスタートアップに" + (_autoStart.Checked ? "登録" : "解除") + "できませんでした。ほかの設定は保存していません。\r\n\r\n" + ex.Message,
                        "設定", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }

            _services.DefaultCc = _cc.Text;
            _services.MarkCategory = _category.Checked;
            _services.TrackMailOnStartup = _trackOnStartup.Checked;
            _services.TrackMailPeriodically = _trackPeriodically.Checked;
            _services.CloseToTray = _closeToTray.Checked;
            _services.TrackMailIntervalMinutes = MailPeriodicTracking.IntervalChoices[_trackInterval.SelectedIndex];
            _services.CompanyName = _company.Text;
            _services.PersonName = _person.Text;
            _services.Contact = _contact.Text;
            _services.WorkspaceRoot = path;
            DialogResult = DialogResult.OK;
        }
    }
}
