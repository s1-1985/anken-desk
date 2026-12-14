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
        private string? _templateKind; // 雛形の欄に表示している種類
        private string _templateLoaded = ""; // その種類の保存済みの雛形（書き換えの有無を比べる）
        private bool _reloading;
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
            _list.SelectedIndexChanged += (s, e) => SelectionChanged();
            var templateHelp = new Label { Left = 500, Top = 346, Width = 340, Height = 88,
                Text = "この種類の案件で「フォルダを作る…」を押したとき、案件のフォルダの中に作るフォルダです（1行に1つ）。作ったフォルダは、雛形を変えても変わりません。" };
            var saveTemplate = Button("雛形を保存", false, 690, 440, () =>
            {
                var kind = Selected();
                _services.Db.SetProjectKindFolderTemplate(kind, _template.Text);
                return kind;
            }, keepTemplateEdits: false);

            var add = Button("追加", true, 330, 44, () =>
            {
                // 追加すると新しい種類を選ぶので、書きかけの雛形は先に保存するか捨てるかを決めてもらう
                if (!ConfirmLeaveTemplate()) return _templateKind;
                _services.Db.AddProjectKind(_name.Text);
                return _name.Text.Trim();
            });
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
                    return null;
                }

                return kind; // やめたら、同じ種類を選んだままにする
            });
            var up = Button("上へ", false, 330, 212, () => MoveKind(-1));
            var down = Button("下へ", false, 330, 260, () => MoveKind(1));
            var close = UiStyle.CreateButton("閉じる", false, 150);
            close.Left = 330; close.Top = 440;
            close.Click += (s, e) => Close();
            CancelButton = close;
            FormClosing += (s, e) => { if (!ConfirmLeaveTemplate()) e.Cancel = true; };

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
            _templateKind = kind;
            _templateLoaded = _template.Text;
        }

        // 雛形の欄に、保存していない書き換えがあるか
        private bool TemplateDirty => _templateKind != null && Normalize(_template.Text) != Normalize(_templateLoaded);
        private static string Normalize(string text) => text.Replace("\r\n", "\n").TrimEnd();

        /// <summary>書きかけの雛形があれば、保存するか捨てるかを聞く。やめたらfalse。</summary>
        private bool ConfirmLeaveTemplate()
        {
            if (!TemplateDirty) return true;
            var answer = MessageBox.Show(this, "種類「" + _templateKind + "」のフォルダの雛形が、保存されていません。保存しますか？\r\n（「いいえ」で書き換えを捨てます）",
                Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button3);
            if (answer == DialogResult.Cancel) return false;
            if (answer == DialogResult.Yes)
            {
                try { _services.Db.SetProjectKindFolderTemplate(_templateKind!, _template.Text); }
                catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException)
                {
                    MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
            }

            if (answer == DialogResult.Yes) _templateLoaded = _template.Text; // 保存した
            else _template.Text = _templateLoaded; // 捨てる：保存済みの内容に戻す
            return true;
        }

        private void SelectionChanged()
        {
            if (_reloading) return;
            var kind = _list.SelectedItem as string;
            if (kind != _templateKind && !ConfirmLeaveTemplate())
            {
                // 選び直しをやめる：元の種類に戻し、書きかけの雛形はそのまま残す
                _reloading = true;
                try { _list.SelectedIndex = _templateKind == null ? -1 : _list.Items.IndexOf(_templateKind); }
                finally { _reloading = false; }
                return;
            }

            _name.Text = kind ?? "";
            if (kind != _templateKind) ShowTemplate();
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
        // keepTemplateEditsなら、操作のあとも同じ種類（名前を変えた種類を含む）を選んでいるとき、書きかけの雛形を残す。
        private Button Button(string text, bool primary, int left, int top, Func<string?> action, bool keepTemplateEdits = true)
        {
            var b = UiStyle.CreateButton(text, primary, 150);
            b.Left = left;
            b.Top = top;
            b.Click += (s, e) =>
            {
                try
                {
                    var editedKind = keepTemplateEdits && TemplateDirty ? _templateKind : null;
                    var editedText = _template.Text;
                    var renamesBefore = _renames.Count;
                    Reload(action() ?? _name.Text.Trim());
                    if (editedKind != null)
                    {
                        var sameKind = editedKind;
                        for (var i = renamesBefore; i < _renames.Count; i++)
                            if (_renames[i].Item1 == sameKind) sameKind = _renames[i].Item2;
                        if (_templateKind == sameKind) _template.Text = editedText; // 保存は「雛形を保存」で行う
                    }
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
            _reloading = true; // 読み直しの途中の選択の変化では、雛形の確認を出さない
            try
            {
                _list.Items.Clear();
                _list.Items.AddRange(kinds.Cast<object>().ToArray());
                var index = select == null ? -1 : kinds.ToList().IndexOf(select);
                if (index >= 0) _list.SelectedIndex = index;
            }
            finally { _reloading = false; }

            _name.Text = _list.SelectedItem as string ?? "";
            ShowTemplate();
        }
    }
}
