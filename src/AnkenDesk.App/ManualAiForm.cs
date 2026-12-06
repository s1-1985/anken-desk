using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>契約内のChatGPTへ利用者が手動で渡す。アプリからは通信しない。</summary>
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
        private readonly Button _copy = UiStyle.CreateButton("相談文をコピー", true, 170);
        private readonly Button _save = UiStyle.CreateButton("相談全文をMDに保存", true, 210);
        private readonly Button _archiveSave = UiStyle.CreateButton("この案件に相談を保存", true, 210);
        private readonly Func<ManualAiExchange, string, DateTimeOffset, ConsultationWriteResult>? _archive;
        private readonly string _archiveDestination;
        private bool _archived;
        private ManualAiExchange? _exchange;

        public ManualAiForm(string initialContext = "",
            Func<ManualAiExchange, string, DateTimeOffset, ConsultationWriteResult>? archive = null, string archiveDestination = "")
        {
            _archive = archive; _archiveDestination = archiveDestination;
            if (initialContext == null || initialContext.Length > ManualAiExchange.MaxTextLength) throw new ArgumentException("参考情報は32000文字以内にしてください。");
            _context.Text = initialContext;
            UiStyle.Apply(this);
            Text = "AI相談（手動連携）";
            ClientSize = new Size(940, 700);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(16) };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, archive == null ? 95 : 130));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.Controls.Add(new Label
            {
                Dock = DockStyle.Fill,
                Text = "AI相談（手動連携）　自動AI接続：無効\r\n"
                    + "確認した相談文を、契約内で利用するChatGPTへ自分で貼り付ける。アプリからの外部通信はない。\r\n"
                    + "業務情報は会社が認めた範囲のみ。回答は提案として扱う。保存前に画面を離れると内容は失われる。"
                    + (archive == null ? "" : "\r\n案件保存先（固定）: " + archiveDestination),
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
            input.Controls.Add(_prepare, 0, 4);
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
            responsePanel.Controls.Add(_response);
            responsePanel.Controls.Add(responseActions);
            responsePanel.Controls.Add(new Label { Text = "ChatGPTの回答を貼り付ける。内容は自動実行・自動反映されない。", Dock = DockStyle.Top, Height = 35 });
            AddTab("3 回答を貼り付け・保存", responsePanel);

            _prepare.Click += (s, e) => Prepare();
            _copy.Click += (s, e) => Copy();
            _save.Click += (s, e) => SaveTranscript();
            _archiveSave.Click += (s, e) => SaveToProject();
        }

        private void Prepare()
        {
            try
            {
                _exchange = new ManualAiExchange(_question.Text, _context.Text, DateTimeOffset.Now);
                _preview.Text = _exchange.Preview;
                _approved.Checked = false;
                _question.ReadOnly = _context.ReadOnly = true;
                _prepare.Enabled = false;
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
                _response.ReadOnly = _archived;
                _save.Enabled = true;
                _archiveSave.Enabled = _archive != null && !_archived;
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
            _approved.Checked = false;
            _copy.Enabled = _save.Enabled = false;
            _archiveSave.Enabled = false;
            _preview.Clear();
            _response.Clear();
            _response.ReadOnly = true;
            _question.ReadOnly = _context.ReadOnly = false;
            _prepare.Enabled = true;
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
