using System;
using System.Drawing;
using System.IO;
using System.Runtime.Serialization;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    internal sealed class DecisionMemoryDraftForm : Form
    {
        private readonly Func<string, string, string, string, MemoryWriteResult> _save;
        private readonly TextBox _title = new TextBox { Dock = DockStyle.Fill, MaxLength = 200 };
        private readonly TextBox _content = Area(8000);
        private readonly TextBox _reason = Area(1000);
        private readonly DateTimePicker _valid = new DateTimePicker { Format = DateTimePickerFormat.Short, ShowCheckBox = true, Checked = false };
        private readonly CheckBox _confirmed = new CheckBox { Text = "出典・本文・理由を確認し、本人の暫定的な判断として記憶へ登録する", AutoSize = true };
        private bool _dirty, _saved;

        public DecisionMemoryDraftForm(DecisionMemoryDraft draft, string projectName, Func<string, string, string, string, MemoryWriteResult> save)
        {
            _save = save; UiStyle.Apply(this); Text = "採用判断から記憶の下書き"; ClientSize = new Size(1040, 780);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 9 };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 150)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 27)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 65));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 27)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 35));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 35)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 35)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
            layout.Controls.Add(new Label { Dock = DockStyle.Fill, Text = "保存先案件: " + projectName + "\r\n元の相談: " + draft.Title
                + "\r\n元の判断: " + draft.DecisionState + " / 版 " + draft.Revision + " / " + draft.DecisionRecordedAt
                + "\r\n相談と判断の出典は自動保持する。別案件への付け替えは行わない。"
                + "\r\n初回登録は「判断・戦略／暫定」。本文は対象範囲と判断理由から作った下書きで、AI回答そのものではない。"
                + "\r\n保存するまで記憶は作られない。事実確認・正式合意・実行済みには使わない。" }, 0, 0);
            _title.Text = draft.Title; _content.Text = draft.Content;
            layout.Controls.Add(_title, 0, 1); layout.Controls.Add(new Label { Text = "本文（確認・修正可。8000文字まで）", Dock = DockStyle.Fill }, 0, 2);
            layout.Controls.Add(_content, 0, 3); layout.Controls.Add(new Label { Text = "記憶に登録する理由（必須。1000文字まで）", Dock = DockStyle.Fill }, 0, 4);
            layout.Controls.Add(_reason, 0, 5); var expiry = new FlowLayoutPanel { Dock = DockStyle.Fill };
            expiry.Controls.Add(new Label { Text = "有効期限（任意）", AutoSize = true }); expiry.Controls.Add(_valid); layout.Controls.Add(expiry, 0, 6);
            layout.Controls.Add(_confirmed, 0, 7); var button = UiStyle.CreateButton("確認した下書きを記憶へ登録", true, 290);
            button.Click += (s, e) => Save(); layout.Controls.Add(button, 0, 8); Controls.Add(layout);
            _title.TextChanged += (s, e) => _dirty = true; _content.TextChanged += (s, e) => _dirty = true; _reason.TextChanged += (s, e) => _dirty = true;
            _valid.ValueChanged += (s, e) => _dirty = true; _confirmed.CheckedChanged += (s, e) => _dirty = true;
            FormClosing += (s, e) =>
            {
                if (_dirty && !_saved && MessageBox.Show(this, "保存していない下書きの編集を破棄しますか？", Text, MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) e.Cancel = true;
            };
        }
        private void Save()
        {
            try
            {
                if (!_confirmed.Checked) throw new InvalidOperationException("出典と本文・理由を確認してください。");
                var result = _save(_title.Text, _content.Text, _reason.Text, _valid.Checked ? _valid.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture) : "");
                _saved = true;
                MessageBox.Show(this, result.ViewError.Length == 0 ? "案件記憶に暫定の判断として登録した。案件記憶画面から参照・訂正できる。" : result.ViewError,
                    Text, MessageBoxButtons.OK, result.ViewError.Length == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                DialogResult = DialogResult.OK; Close();
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is IOException || ex is InvalidDataException
                || ex is UnauthorizedAccessException || ex is SerializationException || ex is FormatException || ex is Microsoft.Data.Sqlite.SqliteException)
            { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
        private static TextBox Area(int limit) => new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, MaxLength = limit, AcceptsReturn = true };
    }
}
