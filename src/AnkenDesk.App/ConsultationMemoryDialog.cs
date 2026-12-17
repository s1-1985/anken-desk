using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    internal sealed class ConsultationMemoryDialog : Form
    {
        private readonly TextBox _query = new TextBox { Width = 350 };
        private readonly CheckedListBox _results = new CheckedListBox
        {
            Dock = DockStyle.Fill, CheckOnClick = true, HorizontalScrollbar = true
        };
        private readonly TextBox _preview = new TextBox
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical
        };
        private readonly Label _status = new Label { Dock = DockStyle.Fill };
        private readonly IReadOnlyDictionary<Guid, string> _names;
        private readonly Func<string, MemorySearchResult> _search;
        public IReadOnlyList<MemorySearchHit> SelectedMemories { get; private set; } = Array.Empty<MemorySearchHit>();

        public ConsultationMemoryDialog(IReadOnlyDictionary<Guid, string> names, Func<string, MemorySearchResult> search,
            IReadOnlyList<MemorySearchHit> previous)
        {
            _names = names;
            _search = search;
            UiStyle.Apply(this);
            Text = "相談に添える別案件の記憶";
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(750, 490);
            MinimumSize = new Size(560, 420);
            ShowInTaskbar = false;

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), ColumnCount = 1, RowCount = 5 };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 84));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
            var searchBar = new FlowLayoutPanel { Dock = DockStyle.Fill };
            searchBar.Controls.Add(new Label
            {
                AutoSize = true,
                Text = "同じ得意先の別案件を検索。検索し直すとチェックを解除する。"
            });
            searchBar.SetFlowBreak(searchBar.Controls[0], true);
            _query.AccessibleName = "記憶を検索する語";
            var searchButton = UiStyle.CreateButton("検索", false, 90);
            searchButton.Click += (s, e) => Search();
            searchBar.Controls.Add(_query);
            searchBar.Controls.Add(searchButton);
            AcceptButton = searchButton;
            root.Controls.Add(searchBar, 0, 0);
            root.Controls.Add(_results, 0, 1);
            root.Controls.Add(_preview, 0, 2);
            root.Controls.Add(_status, 0, 3);

            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            var cancel = UiStyle.CreateButton("キャンセル", false, 115);
            cancel.DialogResult = DialogResult.Cancel;
            CancelButton = cancel;
            var use = UiStyle.CreateButton("チェックした記憶を使う", true, 210);
            use.Click += (s, e) => UseSelection();
            actions.Controls.Add(cancel);
            actions.Controls.Add(use);
            root.Controls.Add(actions, 0, 4);
            Controls.Add(root);

            _results.SelectedIndexChanged += (s, e) => ShowPreview();
            foreach (var hit in previous) _results.Items.Add(new Row(SourceName(hit), hit), true);
            _status.Text = previous.Count == 0 ? "検索する語を入力してください。" : "現在の選択。すべて外して確定すると選択を解除する。";
        }

        private void Search()
        {
            var query = _query.Text.Trim();
            if (query.Length == 0)
            {
                _status.Text = "検索する語を入力してください。";
                return;
            }
            _results.Items.Clear();
            _preview.Clear();
            try
            {
                var found = Background.Run(this, "同じ得意先の別案件の記憶を探しています。", () => _search(query));
                foreach (var hit in found.Hits) _results.Items.Add(new Row(SourceName(hit), hit));
                _status.Text = found.Hits.Count + "件" + (found.Truncated ? "（上限。検索語を追加して絞り込んでください）" : "")
                    + (found.Problems.Count > 0 ? " / 読めなかった案件 " + found.Problems.Count + "件" : "");
            }
            catch (InvalidOperationException ex) { _status.Text = ex.Message; }
        }

        private void ShowPreview()
        {
            if (!(_results.SelectedItem is Row row)) { _preview.Clear(); return; }
            var entry = row.Hit.Entry;
            var preview = row + "\n発生日 " + entry.OccurredOn + " / 有効期限 "
                + (entry.ValidUntil.Length == 0 ? "未指定" : entry.ValidUntil)
                + "\n\n" + entry.Content + "\n\n根拠メモ\n" + entry.EvidenceNote;
            _preview.Text = preview.Replace("\r\n", "\n").Replace("\n", "\r\n");
        }

        private void UseSelection()
        {
            if (_results.CheckedItems.Count > LocalDocumentStore.ConsultationMemoryMax)
            {
                _status.Text = "別案件の記憶は" + LocalDocumentStore.ConsultationMemoryMax + "件以内で選んでください。";
                return;
            }
            SelectedMemories = _results.CheckedItems.Cast<Row>().Select(row => row.Hit).ToArray();
            DialogResult = DialogResult.OK;
        }

        private string SourceName(MemorySearchHit hit) => _names.TryGetValue(hit.ProjectId, out var name) ? name : hit.ProjectId.ToString("N");

        private sealed class Row
        {
            private readonly string _source;
            public MemorySearchHit Hit { get; }
            public Row(string source, MemorySearchHit hit) { _source = source; Hit = hit; }
            public override string ToString() => _source + " / " + Hit.StateLabel + " / " + Hit.Entry.Kind + " / " + Hit.Entry.Title + " / v" + Hit.Entry.Revision;
        }
    }
}
