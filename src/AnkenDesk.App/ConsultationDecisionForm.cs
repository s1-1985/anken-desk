using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    internal sealed class ConsultationDecisionForm : Form
    {
        private readonly ConsultationDecisionSnapshot _snapshot;
        private readonly Func<Guid, long, string, string, string, ConsultationDecisionWriteResult> _save;
        private readonly Guid _eventId = Guid.NewGuid();
        private readonly ComboBox _state = new ComboBox { Width = 180, DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly TextBox _scope = Area(false, 4000);
        private readonly TextBox _reason = Area(false, 2000);
        private readonly CheckBox _confirmed = new CheckBox { Text = "この対象・採否・理由を本人の判断として記録する", AutoSize = true };
        private bool _dirty, _saved;

        public ConsultationDecisionForm(ConsultationDecisionSnapshot snapshot,
            Func<Guid, long, string, string, string, ConsultationDecisionWriteResult> save)
        {
            _snapshot = snapshot; _save = save; UiStyle.Apply(this); Text = "相談への判断・理由"; ClientSize = new Size(1000, 720);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 2 };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 130)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.Controls.Add(new Label { Dock = DockStyle.Fill, Text = "保存先案件: " + snapshot.Consultation.ProjectName + " / " + snapshot.Consultation.ProjectId
                + "\r\n相談ID: " + snapshot.Consultation.RequestId + "　最新の記録: " + (snapshot.Current?.State ?? "未記録") + " / 版 " + snapshot.History.Count
                + "\r\n採用は本人の方針判断であり、事実確認・相手との合意・実行済みを意味しない。"
                + "\r\n最新記録は記載した対象範囲についての判断。他の提案を判断済みとはみなさない。"
                + "\r\n以前の判断は残る。対象・採用範囲と今回の理由を入力する。見積・記憶・メールは変更しない。" }, 0, 0);
            var tabs = new TabControl { Dock = DockStyle.Fill };
            var source = Area(true, int.MaxValue); source.Text = snapshot.Consultation.Transcript(); Add("1 相談全文", source);
            var history = Area(true, int.MaxValue);
            history.Text = snapshot.History.Count == 0 ? "判断は未記録。" : string.Join("\r\n\r\n", snapshot.History.Select(e =>
                "版 " + e.Revision + " / " + e.State + " / " + e.RecordedAt + "\r\n対象・採用範囲:\r\n" + e.Scope + "\r\n理由:\r\n" + e.Reason));
            Add("2 判断履歴", history);
            var editor = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7 };
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 42)); editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
            editor.RowStyles.Add(new RowStyle(SizeType.Percent, 50)); editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
            editor.RowStyles.Add(new RowStyle(SizeType.Percent, 50)); editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 35)); editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
            _state.Items.AddRange(LocalDocumentStore.ConsultationDecisionStates.Cast<object>().ToArray());
            if (snapshot.Current != null) { _state.SelectedItem = snapshot.Current.State; _scope.Text = snapshot.Current.Scope; }
            editor.Controls.Add(_state, 0, 0); editor.Controls.Add(new Label { Text = "対象・採用範囲（必須。何を採用/見送るかを具体的に）", Dock = DockStyle.Fill }, 0, 1);
            editor.Controls.Add(_scope, 0, 2); editor.Controls.Add(new Label { Text = "今回の理由・変更理由（必須）", Dock = DockStyle.Fill }, 0, 3);
            editor.Controls.Add(_reason, 0, 4); editor.Controls.Add(_confirmed, 0, 5);
            var button = UiStyle.CreateButton("判断を履歴に追記", true, 200); button.Click += (s, e) => Save(); editor.Controls.Add(button, 0, 6);
            Add("3 判断を記録", editor); layout.Controls.Add(tabs, 0, 1); Controls.Add(layout);
            _state.SelectedIndexChanged += (s, e) => _dirty = true; _scope.TextChanged += (s, e) => _dirty = true;
            _reason.TextChanged += (s, e) => _dirty = true; _confirmed.CheckedChanged += (s, e) => _dirty = true;
            FormClosing += (s, e) =>
            {
                if (_dirty && !_saved && MessageBox.Show(this, "保存していない判断の入力を破棄して閉じますか？", Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) e.Cancel = true;
            };
            void Add(string title, Control content) { var page = new TabPage(title) { Padding = new Padding(8) }; page.Controls.Add(content); tabs.TabPages.Add(page); }
        }
        private void Save()
        {
            try
            {
                if (!_confirmed.Checked) throw new InvalidOperationException("対象・採否・理由を確認してください。");
                var result = _save(_eventId, _snapshot.History.Count, _state.SelectedItem as string ?? "", _scope.Text, _reason.Text);
                _saved = true;
                if (result.ViewError.Length > 0) MessageBox.Show(this, result.ViewError, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                DialogResult = DialogResult.OK; Close();
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is IOException || ex is InvalidDataException
                || ex is UnauthorizedAccessException || ex is SerializationException || ex is FormatException || ex is Microsoft.Data.Sqlite.SqliteException)
            { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
        private static TextBox Area(bool readOnly, int maxLength) => new TextBox { Dock = DockStyle.Fill, Multiline = true,
            ReadOnly = readOnly, MaxLength = maxLength, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true };
    }
}
