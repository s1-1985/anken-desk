using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    internal sealed class PromptPresetsForm : Form
    {
        private readonly AnkenDb _db;
        private readonly string _currentQuestion;
        private readonly ComboBox _list = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly TextBox _preview = TextArea(true);
        private readonly Button _edit = UiStyle.CreateButton("編集…", false, 80);
        private readonly Button _remove = UiStyle.CreateButton("削除…", false, 80);
        public string SelectedText { get; private set; } = "";
        private PromptPreset? Selected => (_list.SelectedItem as PresetRow)?.Preset;

        public PromptPresetsForm(AnkenDb db, string currentQuestion)
        {
            _db = db;
            _currentQuestion = currentQuestion;
            UiStyle.Apply(this);
            Text = "相談の定型文";
            ClientSize = new Size(700, 470);
            MinimumSize = new Size(620, 390);
            ShowInTaskbar = false;

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), ColumnCount = 1, RowCount = 4 };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
            root.Controls.Add(new Label { Dock = DockStyle.Fill, Text = "選んだ文面を相談内容の末尾に追加する。定型文はこのアプリの設定として保存する。" }, 0, 0);
            _list.AccessibleName = "定型文";
            root.Controls.Add(_list, 0, 1);
            root.Controls.Add(_preview, 0, 2);

            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill };
            var use = UiStyle.CreateButton("相談内容に追加", true, 148);
            var add = UiStyle.CreateButton("新規登録…", false, 100);
            var close = UiStyle.CreateButton("閉じる", false, 80);
            close.DialogResult = DialogResult.Cancel;
            CancelButton = close;
            use.Click += (s, e) =>
            {
                if (Selected is PromptPreset preset)
                {
                    SelectedText = preset.Text;
                    DialogResult = DialogResult.OK;
                }
            };
            add.Click += (s, e) => Run(this, () => Edit(null));
            _edit.Click += (s, e) => Run(this, () => Edit(Selected));
            _remove.Click += (s, e) => Run(this, Remove);
            actions.Controls.AddRange(new Control[] { use, add, _edit, _remove, close });
            root.Controls.Add(actions, 0, 3);
            Controls.Add(root);
            _list.SelectedIndexChanged += (s, e) => ShowSelection();
            Reload();
        }

        private void Reload(Guid? id = null)
        {
            var rows = PromptPreset.BuiltIns.Concat(_db.ListPromptPresets()).Select(preset => new PresetRow(preset)).ToList();
            _list.DataSource = rows;
            if (id.HasValue) _list.SelectedItem = rows.Single(row => row.Preset.Id == id.Value);
            ShowSelection();
        }

        private void ShowSelection()
        {
            var preset = Selected;
            _preview.Text = WindowsText(preset?.Text ?? "");
            _edit.Enabled = _remove.Enabled = preset?.IsBuiltIn == false;
        }

        private void Edit(PromptPreset? original)
        {
            using (var editor = new Form { Text = original == null ? "定型文を登録" : "定型文を編集", ClientSize = new Size(660, 420),
                MinimumSize = new Size(460, 350), ShowInTaskbar = false })
            {
                UiStyle.Apply(editor);
                var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), ColumnCount = 1, RowCount = 5 };
                root.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
                root.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
                root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
                root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                root.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
                var name = new TextBox
                {
                    Dock = DockStyle.Fill, Text = original?.Name ?? "", MaxLength = AnkenDb.MaxPromptPresetNameLength, AccessibleName = "名前"
                };
                var text = TextArea(false);
                text.Text = WindowsText(original?.Text ?? _currentQuestion);
                text.AccessibleName = "定型文の本文";
                root.Controls.Add(new Label { Text = "名前", Dock = DockStyle.Fill }, 0, 0);
                root.Controls.Add(name, 0, 1);
                root.Controls.Add(new Label { Text = "繰り返し使う文面を入力してください。", Dock = DockStyle.Fill }, 0, 2);
                root.Controls.Add(text, 0, 3);
                var actions = new FlowLayoutPanel { Dock = DockStyle.Fill };
                var save = UiStyle.CreateButton("登録する", true, 125);
                var cancel = UiStyle.CreateButton("キャンセル", false, 110);
                cancel.DialogResult = DialogResult.Cancel;
                editor.CancelButton = cancel;
                PromptPreset? saved = null;
                save.Click += (s, e) => Run(editor, () =>
                {
                    saved = _db.SavePromptPreset(name.Text, text.Text, original);
                    editor.DialogResult = DialogResult.OK;
                });
                actions.Controls.AddRange(new Control[] { save, cancel });
                root.Controls.Add(actions, 0, 4);
                editor.Controls.Add(root);
                if (editor.ShowDialog(this) == DialogResult.OK && saved != null) Reload(saved.Id);
            }
        }

        private void Remove()
        {
            var preset = Selected;
            if (preset == null || MessageBox.Show(this, "定型文「" + preset.Name + "」を削除しますか。", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            _db.DeletePromptPreset(preset);
            Reload();
        }

        private static void Run(Form owner, Action action)
        {
            try { action(); }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is IOException || ex is InvalidDataException
                || ex is SerializationException || ex is Microsoft.Data.Sqlite.SqliteException)
            { MessageBox.Show(owner, ex.Message, owner.Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        private static string WindowsText(string text) => text.Replace("\r\n", "\n").Replace("\n", "\r\n");
        private static TextBox TextArea(bool readOnly) => new TextBox
        {
            Dock = DockStyle.Fill, Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical, ReadOnly = readOnly
        };

        private sealed class PresetRow
        {
            public PromptPreset Preset { get; }
            public PresetRow(PromptPreset preset) => Preset = preset;
            public override string ToString() => (Preset.IsBuiltIn ? "標準　" : "登録　") + Preset.Name;
        }
    }
}
