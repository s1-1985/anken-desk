using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>
    /// 案件の種類（見積依頼・価格・納期など）を登録・名前の変更・削除・並べ替えする（PROJECT_HIERARCHY.md）。
    /// 名前を変えると、その種類の案件もそろう。使っている案件がある種類は削除できない。
    /// </summary>
    internal sealed class ProjectKindsForm : Form
    {
        private readonly AppServices _services;
        private readonly ListBox _list = new ListBox { Left = 16, Top = 44, Width = 300, Height = 330, IntegralHeight = false };
        private readonly TextBox _name = new TextBox { Left = 16, Top = 388, Width = 300, MaxLength = 100 };
        // 種類ごとのフォルダの雛形（DECISIONS.md 05）。1行に1つのフォルダ名。
        private readonly TextBox _template = new TextBox { Left = 500, Top = 70, Width = 340, Height = 270, Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true };
        private readonly Label _templateCaption = new Label { Left = 500, Top = 44, Width = 340, Height = 24 };
        private readonly System.Collections.Generic.List<(string Old, string New)> _renames = new System.Collections.Generic.List<(string Old, string New)>();

        public ProjectKindsForm(AppServices services)
        {
            _services = services;
            UiStyle.Apply(this);
            Text = "案件の種類の登録";
            ClientSize = new Size(860, 500);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = false;
            MaximizeBox = false;

            var help = new Label { Text = "種類は、案件の「種別」の候補になります。上から順に並びます。", Left = 16, Top = 12, Width = 470, Height = 26 };
            _list.SelectedIndexChanged += (s, e) => { _name.Text = _list.SelectedItem as string ?? ""; ShowTemplate(); };
            var templateHelp = new Label { Left = 500, Top = 346, Width = 340, Height = 88,
                Text = "この種類の案件で「フォルダを作る…」を押したとき、案件のフォルダの中に作るフォルダです（1行に1つ）。作ったフォルダは、雛形を変えても変わりません。" };
            var saveTemplate = Button("雛形を保存", false, 690, 440, () =>
            {
                var kind = Selected();
                _services.Db.SetProjectKindFolderTemplate(kind, _template.Text);
                return kind;
            });

            var add = Button("追加", true, 330, 44, () => _services.Db.AddProjectKind(_name.Text));
            var rename = Button("名前を変更", false, 330, 92, () =>
            {
                var old = Selected();
                _services.Db.RenameProjectKind(old, _name.Text);
                _renames.Add((old, _name.Text.Trim()));
                return _name.Text.Trim();
            });
            var delete = Button("削除", false, 330, 140, () =>
            {
                var kind = Selected();
                if (MessageBox.Show(this, "種類「" + kind + "」を削除します。\r\n（使っている案件がある種類は削除できません）", "削除の確認",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                {
                    _services.Db.DeleteProjectKind(kind);
                }

                return null;
            });
            var up = Button("上へ", false, 330, 212, () => MoveKind(-1));
            var down = Button("下へ", false, 330, 260, () => MoveKind(1));
            var close = UiStyle.CreateButton("閉じる", false, 150);
            close.Left = 330; close.Top = 440;
            close.Click += (s, e) => Close();
            CancelButton = close;

            Controls.AddRange(new Control[] { help, _list, _name, add, rename, delete, up, down, close, _templateCaption, _template, templateHelp, saveTemplate });
            Load += (s, e) => Reload(null);
        }

        /// <summary>この画面で名前を変えた種類なら、変更後の名前（何度か変えたときは最後の名前）。変えていなければnull。</summary>
        public string? Renamed(string kind)
        {
            string? result = null;
            foreach (var (old, renamedTo) in _renames)
            {
                if (old == (result ?? kind)) result = renamedTo;
            }

            return result;
        }

        private void ShowTemplate()
        {
            var kind = _list.SelectedItem as string;
            _template.Enabled = kind != null;
            _templateCaption.Text = kind == null ? "フォルダの雛形（種類を選ぶ）" : "「" + kind + "」のフォルダの雛形";
            _template.Text = kind == null ? "" : string.Join("\r\n", _services.Db.GetProjectKindFolderTemplate(kind));
        }

        private string Selected() => _list.SelectedItem as string ?? throw new InvalidOperationException("一覧から種類を選んでください。");

        private string MoveKind(int step)
        {
            var kind = Selected();
            var kinds = _services.Db.ListProjectKinds().ToList();
            var index = kinds.IndexOf(kind);
            var target = index + step;
            if (index < 0 || target < 0 || target >= kinds.Count) return kind;
            kinds.RemoveAt(index);
            kinds.Insert(target, kind);
            _services.Db.SetProjectKindOrder(kinds);
            return kind;
        }

        // actionは、操作のあとに選んでおく種類を返す（nullなら入力欄の名前）。
        private Button Button(string text, bool primary, int left, int top, Func<string?> action)
        {
            var b = UiStyle.CreateButton(text, primary, 150);
            b.Left = left;
            b.Top = top;
            b.Click += (s, e) =>
            {
                try
                {
                    Reload(action() ?? _name.Text.Trim());
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException)
                {
                    MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };
            return b;
        }

        private Button Button(string text, bool primary, int left, int top, Action action)
            => Button(text, primary, left, top, () => { action(); return null; });

        private void Reload(string? select)
        {
            var kinds = _services.Db.ListProjectKinds();
            _list.Items.Clear();
            _list.Items.AddRange(kinds.Cast<object>().ToArray());
            var index = select == null ? -1 : kinds.ToList().IndexOf(select);
            if (index >= 0) _list.SelectedIndex = index;
            else _name.Text = "";
            ShowTemplate();
        }
    }
}
